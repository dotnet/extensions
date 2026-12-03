// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Diagnostics;
using Microsoft.Extensions.Http.Logging.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;
using Microsoft.Shared.Pools;

namespace Microsoft.Extensions.Http.Logging;

internal sealed class HttpClientLogger : IHttpClientAsyncLogger, IDisposable
{
    private const string SyncLoggingExceptionMessage = "Synchronous logging is not supported";

    private readonly ObjectPool<List<KeyValuePair<string, string>>> _headersPool =
        PoolFactory.CreateListPool<KeyValuePair<string, string>>();

    private readonly ObjectPool<LogRecord> _logRecordPool =
        PoolFactory.CreateResettingPool<LogRecord>();

    private readonly IDisposable? _optionsChangeRegistration;
    private volatile bool _disposed;
    private ILogger<HttpClientLogger> _logger;
    private IHttpRequestReader _httpRequestReader;
    private IHttpClientLogEnricher[] _enrichers;
    private State _state;

    public HttpClientLogger(
        IServiceProvider serviceProvider,
        ILogger<HttpClientLogger> logger,
        IEnumerable<IHttpClientLogEnricher> enrichers,
        IOptionsMonitor<LoggingOptions> optionsMonitor,
        [ServiceKey] string? serviceKey = null)
        : this(
              logger,
              serviceProvider.GetRequiredOrKeyedRequiredService<IHttpRequestReader>(serviceKey),
              enrichers,
              optionsMonitor.GetKeyedOrCurrent(serviceKey))
    {
        // Rebuild the snapshot when the options for this instance change. The callback receives the
        // name of the changed options instance, so keyed loggers only rebuild for their own client.
        _optionsChangeRegistration = optionsMonitor.OnChange((_, name) =>
        {
            if (name == (serviceKey ?? Options.Options.DefaultName))
            {
                Volatile.Write(ref _state, CreateState(optionsMonitor.GetKeyedOrCurrent(serviceKey)));
            }
        });
    }

    internal HttpClientLogger(
        ILogger<HttpClientLogger> logger,
        IHttpRequestReader httpRequestReader,
        IEnumerable<IHttpClientLogEnricher> enrichers,
        LoggingOptions options)
    {
        _logger = logger;
        _httpRequestReader = httpRequestReader;
        _enrichers = enrichers.Where(static x => x is not null).ToArray();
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

    private static State CreateState(LoggingOptions options) => new(
        options.LogRequestStart,
        options.ResponseHeadersDataClasses.Count > 0,
        options.RequestHeadersDataClasses.Count > 0,
        options.RequestPathParameterRedactionMode == HttpRouteParameterRedactionMode.None);

    /// <summary>
    /// The options-derived values, rebuilt whenever <see cref="LoggingOptions"/> change.
    /// Kept in a single immutable snapshot so a request always observes a consistent set of settings.
    /// </summary>
    private sealed class State
    {
        public State(bool logRequestStart, bool logResponseHeaders, bool logRequestHeaders, bool pathParametersRedactionSkipped)
        {
            LogRequestStart = logRequestStart;
            LogResponseHeaders = logResponseHeaders;
            LogRequestHeaders = logRequestHeaders;
            PathParametersRedactionSkipped = pathParametersRedactionSkipped;
        }

        public bool LogRequestStart { get; }

        public bool LogResponseHeaders { get; }

        public bool LogRequestHeaders { get; }

        public bool PathParametersRedactionSkipped { get; }
    }

    public async ValueTask<object?> LogRequestStartAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var state = Volatile.Read(ref _state);
        var logRecord = _logRecordPool.Get();

        List<KeyValuePair<string, string>>? requestHeadersBuffer = null;
        if (state.LogRequestHeaders)
        {
            requestHeadersBuffer = _headersPool.Get();
        }

        try
        {
            await _httpRequestReader.ReadRequestAsync(logRecord, request, requestHeadersBuffer, cancellationToken).ConfigureAwait(false);

            if (state.LogRequestStart)
            {
                Log.OutgoingRequest(_logger, LogLevel.Information, logRecord);
            }

            return logRecord;
        }
        catch (Exception ex)
        {
            // If redaction is skipped, we can log unredacted request path; otherwise use "logRecord.Path" (even though it might not be set):
            var pathToLog = state.PathParametersRedactionSkipped
                ? request.RequestUri?.AbsolutePath
                : logRecord.Path;

            Log.RequestReadError(_logger, ex, request.Method, request.RequestUri?.Host, pathToLog);

            // Return back pooled objects (since the logRecord wasn't fully prepared):
            _logRecordPool.Return(logRecord);

            if (requestHeadersBuffer is not null)
            {
                _headersPool.Return(requestHeadersBuffer);
            }

            // Recommendation is to swallow the exception (logger shouldn't throw), so we don't re-throw here:
            return null;
        }
    }

    public ValueTask LogRequestStopAsync(
        object? context,
        HttpRequestMessage request,
        HttpResponseMessage response,
        TimeSpan elapsed,
        CancellationToken cancellationToken = default)
            => LogResponseAsync(context, request, response, null, elapsed, cancellationToken);

    public ValueTask LogRequestFailedAsync(
        object? context,
        HttpRequestMessage request,
        HttpResponseMessage? response,
        Exception exception,
        TimeSpan elapsed,
        CancellationToken cancellationToken = default)
            => LogResponseAsync(context, request, response, exception, elapsed, cancellationToken);

    public object? LogRequestStart(HttpRequestMessage request)
        => throw new NotSupportedException(SyncLoggingExceptionMessage);

    public void LogRequestStop(object? context, HttpRequestMessage request, HttpResponseMessage response, TimeSpan elapsed)
        => throw new NotSupportedException(SyncLoggingExceptionMessage);

    public void LogRequestFailed(object? context, HttpRequestMessage request, HttpResponseMessage? response, Exception exception, TimeSpan elapsed)
        => throw new NotSupportedException(SyncLoggingExceptionMessage);

    private static LogLevel GetLogLevel(LogRecord logRecord)
    {
        const int HttpErrorsRangeStart = 400;
        const int HttpErrorsRangeEnd = 599;
        int statusCode = logRecord.StatusCode!.Value;

        if (statusCode >= HttpErrorsRangeStart && statusCode <= HttpErrorsRangeEnd)
        {
            return LogLevel.Error;
        }

        return LogLevel.Information;
    }

    private async ValueTask LogResponseAsync(
        object? context,
        HttpRequestMessage request,
        HttpResponseMessage? response,
        Exception? exception,
        TimeSpan elapsed,
        CancellationToken cancellationToken)
    {
        var state = Volatile.Read(ref _state);

        if (context is not LogRecord logRecord)
        {
            var requestState = response is null
                ? "failed"
                : "completed";

            Log.LoggerContextMissing(_logger, exception, requestState, request.Method, request.RequestUri?.Host);
            return;
        }

        LoggerMessageState? loggerMessageState = null;
        List<KeyValuePair<string, string>>? responseHeadersBuffer = null;
        try
        {
            if (response is not null)
            {
                if (state.LogResponseHeaders)
                {
                    responseHeadersBuffer = _headersPool.Get();
                }

                await _httpRequestReader.ReadResponseAsync(logRecord, response, responseHeadersBuffer, cancellationToken).ConfigureAwait(false);
            }

            loggerMessageState = LoggerMessageHelper.ThreadLocalState;
            FillLogRecord(logRecord, loggerMessageState, in elapsed, request, response, exception);

            if (exception is null)
            {
                Log.OutgoingRequest(_logger, GetLogLevel(logRecord), logRecord);
            }
            else
            {
                Log.OutgoingRequestError(_logger, logRecord, exception);
            }
        }
        catch (Exception ex)
        {
            // Logger shouldn't throw, so we just log the exception and don't re-throw it:
            Log.ResponseReadError(_logger, ex, request.Method, logRecord.Host, logRecord.Path);
        }
        finally
        {
            var requestHeadersBuffer = logRecord.RequestHeaders; // Store the value first, and then return logRecord to the pool.
            _logRecordPool.Return(logRecord);
            loggerMessageState?.Clear();

            if (responseHeadersBuffer is not null)
            {
                _headersPool.Return(responseHeadersBuffer);
            }

            if (requestHeadersBuffer is not null)
            {
                _headersPool.Return(requestHeadersBuffer);
            }
        }
    }

    private void FillLogRecord(
        LogRecord logRecord, LoggerMessageState loggerMessageState, in TimeSpan elapsed,
        HttpRequestMessage request, HttpResponseMessage? response, Exception? exception)
    {
        foreach (var enricher in _enrichers)
        {
            try
            {
                enricher.Enrich(loggerMessageState, request, response, exception);
            }
            catch (Exception e)
            {
                Log.EnrichmentError(_logger, e, enricher.GetType().FullName, request.Method, logRecord.Host, logRecord.Path);
            }
        }

        logRecord.EnrichmentTags = loggerMessageState;
        logRecord.Duration = (long)elapsed.TotalMilliseconds;
    }
}
