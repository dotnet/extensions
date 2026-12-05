// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Compliance.Classification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.Shared.Diagnostics;
using Microsoft.Shared.Pools;

namespace Microsoft.Extensions.Http.Logging.Internal;

internal sealed class HttpRequestReader : IHttpRequestReader, IDisposable
{
    private readonly IHttpRouteFormatter _routeFormatter;
    private readonly IHttpRouteParser _httpRouteParser;
    private readonly IHttpHeadersReader _httpHeadersReader;
    private readonly IOutgoingRequestContext _requestMetadataContext;
    private readonly HttpDependencyMetadataResolver? _dependencyMetadataResolver;
    private readonly IDisposable? _optionsChangeRegistration;
    private volatile bool _disposed;
    private State _state;

    public HttpRequestReader(
        IServiceProvider serviceProvider,
        IOptionsMonitor<LoggingOptions> optionsMonitor,
        IHttpRouteFormatter routeFormatter,
        IHttpRouteParser httpRouteParser,
        IOutgoingRequestContext requestMetadataContext,
        HttpDependencyMetadataResolver? dependencyMetadataResolver = null,
        [ServiceKey] string? serviceKey = null)
        : this(
              optionsMonitor.GetKeyedOrCurrent(serviceKey),
              routeFormatter,
              httpRouteParser,
              serviceProvider.GetRequiredOrKeyedRequiredService<IHttpHeadersReader>(serviceKey),
              requestMetadataContext,
              dependencyMetadataResolver)
    {
        // Rebuild the snapshot when the options for this instance change. The callback receives the
        // name of the changed options instance, so keyed readers only rebuild for their own client.
        _optionsChangeRegistration = optionsMonitor.OnChange((_, name) =>
        {
            if (name == (serviceKey ?? Options.Options.DefaultName))
            {
                Volatile.Write(ref _state, CreateState(optionsMonitor.GetKeyedOrCurrent(serviceKey)));
            }
        });
    }

    internal HttpRequestReader(
        LoggingOptions options,
        IHttpRouteFormatter routeFormatter,
        IHttpRouteParser httpRouteParser,
        IHttpHeadersReader httpHeadersReader,
        IOutgoingRequestContext requestMetadataContext,
        HttpDependencyMetadataResolver? dependencyMetadataResolver = null)
    {
        _httpHeadersReader = httpHeadersReader;

        _routeFormatter = routeFormatter;
        _httpRouteParser = httpRouteParser;
        _requestMetadataContext = requestMetadataContext;
        _dependencyMetadataResolver = dependencyMetadataResolver;

        _state = CreateState(options);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _optionsChangeRegistration?.Dispose();
    }

    private static State CreateState(LoggingOptions options) => new(options);

    /// <summary>
    /// The options-derived values, rebuilt whenever <see cref="LoggingOptions"/> change.
    /// Kept in a single immutable snapshot so a request always observes a consistent set of settings.
    /// </summary>
    private sealed class State
    {
        public State(LoggingOptions options)
        {
            OutgoingPathLogMode = Throw.IfOutOfRange(options.RequestPathLoggingMode);
            RouteParameterRedactionMode = options.RequestPathParameterRedactionMode;

            DefaultSensitiveParameters = options.RouteParameterDataClasses.ToFrozenDictionary(StringComparer.Ordinal);
            QueryParameterDataClasses = options.RequestQueryParametersDataClasses.ToFrozenDictionary(StringComparer.Ordinal);

            if (options.LogBody)
            {
                LogRequestBody = options.RequestBodyContentTypes.Count > 0;
                LogResponseBody = options.ResponseBodyContentTypes.Count > 0;
            }

            LogRequestHeaders = options.RequestHeadersDataClasses.Count > 0;
            LogResponseHeaders = options.ResponseHeadersDataClasses.Count > 0;
            LogRequestQueryParameters = options.RequestQueryParametersDataClasses.Count > 0;

            // These are not registered in DI as handler today is public, and we would need to make all of those types public.
            // They are not implemented as statics to simplify design and pass less arguments around.
            // Also wanted to encapsulate logic of reading each part of the request to simplify handler logic itself.
            HttpRequestBodyReader = new HttpRequestBodyReader(options);
            HttpResponseBodyReader = new HttpResponseBodyReader(options);
        }

        public OutgoingPathLoggingMode OutgoingPathLogMode { get; }

        public HttpRouteParameterRedactionMode RouteParameterRedactionMode { get; }

        public FrozenDictionary<string, DataClassification> DefaultSensitiveParameters { get; }

        public FrozenDictionary<string, DataClassification> QueryParameterDataClasses { get; }

        public bool LogRequestBody { get; }

        public bool LogResponseBody { get; }

        public bool LogRequestQueryParameters { get; }

        public bool LogRequestHeaders { get; }

        public bool LogResponseHeaders { get; }

        public HttpRequestBodyReader HttpRequestBodyReader { get; }

        public HttpResponseBodyReader HttpResponseBodyReader { get; }
    }

    public async Task ReadResponseAsync(LogRecord logRecord, HttpResponseMessage response,
        List<KeyValuePair<string, string>>? responseHeadersBuffer,
        CancellationToken cancellationToken)
    {
        var state = Volatile.Read(ref _state);

        if (state.LogResponseHeaders)
        {
            _httpHeadersReader.ReadResponseHeaders(response, responseHeadersBuffer);
            logRecord.ResponseHeaders = responseHeadersBuffer;
        }

        if (state.LogResponseBody)
        {
            logRecord.ResponseBody = await state.HttpResponseBodyReader.ReadAsync(response, cancellationToken).ConfigureAwait(false);
        }

        logRecord.StatusCode = (int)response.StatusCode;
    }

    public async Task ReadRequestAsync(LogRecord logRecord, HttpRequestMessage request,
            List<KeyValuePair<string, string>>? requestHeadersBuffer, CancellationToken
            cancellationToken)
    {
        var state = Volatile.Read(ref _state);

        logRecord.Host = request.RequestUri?.Host ?? TelemetryConstants.Unknown;
        logRecord.Method = request.Method;
        GetRedactedPathAndParameters(request, logRecord, state);

        if (state.LogRequestHeaders)
        {
            _httpHeadersReader.ReadRequestHeaders(request, requestHeadersBuffer);
            logRecord.RequestHeaders = requestHeadersBuffer;
        }

        if (state.LogRequestBody)
        {
            logRecord.RequestBody = await state.HttpRequestBodyReader.ReadAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        if (state.LogRequestQueryParameters && !string.IsNullOrEmpty(request.RequestUri?.Query))
        {
            logRecord.QueryString = ExtractAndRedactQueryParameters(request.RequestUri!.Query, state);
        }
        else
        {
            logRecord.QueryString = string.Empty;
        }
    }

    private static string UnescapeDataString(ReadOnlySpan<char> value)
    {
#if NET9_0_OR_GREATER
        return Uri.UnescapeDataString(value);
#else
        return Uri.UnescapeDataString(value.ToString());
#endif
    }

    private string ExtractAndRedactQueryParameters(string query, State state)
    {
        var stringBuilder = PoolFactory.SharedStringBuilderPool.Get();
        try
        {
            ReadOnlySpan<char> querySpan = query.AsSpan();
            int length = querySpan.Length;
            int start = 0;

            // Remove leading '?'
            if (length > 0 && querySpan[0] == '?')
            {
                start = 1;
            }

            while (start < length)
            {
                int amp = querySpan.Slice(start).IndexOf('&');
                int end = amp == -1 ? length : start + amp;

                int eq = querySpan.Slice(start, end - start).IndexOf('=');
                if (eq >= 0)
                {
                    var keySpan = querySpan.Slice(start, eq);
                    var valueSpan = querySpan.Slice(start + eq + 1, end - (start + eq + 1));

                    string key = UnescapeDataString(keySpan);
                    string value = UnescapeDataString(valueSpan);

                    // Only process if the key is in the classification dictionary and value is not empty
                    if (!string.IsNullOrEmpty(value) && state.QueryParameterDataClasses.TryGetValue(key, out var classification))
                    {
                        string redacted = _httpHeadersReader.RedactValue(value, classification);

                        // Append to string builder directly with proper encoding
                        if (stringBuilder.Length > 0)
                        {
                            _ = stringBuilder.Append('&');
                        }

                        _ = stringBuilder.Append(Uri.EscapeDataString(key))
                            .Append('=')
                            .Append(Uri.EscapeDataString(redacted));
                    }
                }

                if (amp == -1)
                {
                    break;
                }

                start = end + 1;
            }

            return stringBuilder.ToString();
        }
        finally
        {
            PoolFactory.SharedStringBuilderPool.Return(stringBuilder);
        }
    }

    private void GetRedactedPathAndParameters(HttpRequestMessage request, LogRecord logRecord, State state)
    {
        logRecord.PathParameters = null;
        if (request.RequestUri is null)
        {
            logRecord.Path = TelemetryConstants.Unknown;
            return;
        }

        if (state.RouteParameterRedactionMode == HttpRouteParameterRedactionMode.None)
        {
            logRecord.Path = request.RequestUri.AbsolutePath;
            return;
        }

        var requestMetadata = request.GetRequestMetadata() ??
            _requestMetadataContext.RequestMetadata ??
            _dependencyMetadataResolver?.GetRequestMetadata(request);

        if (requestMetadata == null)
        {
            logRecord.Path = TelemetryConstants.Redacted;
            return;
        }

        var route = requestMetadata.RequestRoute;
        if (route == TelemetryConstants.Unknown)
        {
            logRecord.Path = requestMetadata.RequestName == TelemetryConstants.Unknown
                ? TelemetryConstants.Redacted
                : requestMetadata.RequestName;
            return;
        }

        var routeSegments = _httpRouteParser.ParseRoute(route);

        if (state.OutgoingPathLogMode == OutgoingPathLoggingMode.Formatted)
        {
            logRecord.Path = _routeFormatter.Format(in routeSegments, request.RequestUri.AbsolutePath, state.RouteParameterRedactionMode, state.DefaultSensitiveParameters);
            logRecord.PathParameters = null;
        }
        else
        {
            // Case when logging mode is "OutgoingPathLoggingMode.Structured"
            logRecord.Path = route;
            var routeParams = ArrayPool<HttpRouteParameter>.Shared.Rent(routeSegments.ParameterCount);

            // Setting this value right away to be able to return it back to pool in a callee's "finally" block:
            logRecord.PathParameters = routeParams;
            if (_httpRouteParser.TryExtractParameters(request.RequestUri.AbsolutePath, in routeSegments, state.RouteParameterRedactionMode, state.DefaultSensitiveParameters, ref routeParams))
            {
                logRecord.PathParametersCount = routeSegments.ParameterCount;
            }
        }
    }
}

