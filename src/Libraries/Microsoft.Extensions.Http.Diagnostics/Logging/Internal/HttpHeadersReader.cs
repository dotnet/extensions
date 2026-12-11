// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.Extensions.Compliance.Classification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Telemetry.Internal;

namespace Microsoft.Extensions.Http.Logging.Internal;

internal sealed class HttpHeadersReader : IHttpHeadersReader, IDisposable
{
    private readonly IHttpHeadersRedactor _redactor;
    private readonly ReloadableState<State> _state;

    public HttpHeadersReader(IOptionsMonitor<LoggingOptions> optionsMonitor, IHttpHeadersRedactor redactor, [ServiceKey] string? serviceKey = null)
    {
        _redactor = redactor;
        _state = new ReloadableState<State>(optionsMonitor, CreateState, serviceKey);
    }

    public void Dispose() => _state.Dispose();

    private static State CreateState(LoggingOptions options) => new(
        options.RequestHeadersDataClasses.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
        options.ResponseHeadersDataClasses.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
        options.LogContentHeaders);

    /// <summary>
    /// The options-derived values, rebuilt whenever <see cref="LoggingOptions"/> change.
    /// Kept in a single immutable snapshot so a request always observes a consistent set of settings.
    /// </summary>
    private sealed class State
    {
        public State(
            FrozenDictionary<string, DataClassification> requestHeadersToLog,
            FrozenDictionary<string, DataClassification> responseHeadersToLog,
            bool logContentHeaders)
        {
            RequestHeadersToLog = requestHeadersToLog;
            ResponseHeadersToLog = responseHeadersToLog;
            LogContentHeaders = logContentHeaders;
#if NET
            HeadersCountThreshold = RequestHeadersToLog.Count;
#endif
        }

        public FrozenDictionary<string, DataClassification> RequestHeadersToLog { get; }

        public FrozenDictionary<string, DataClassification> ResponseHeadersToLog { get; }

        public bool LogContentHeaders { get; }

#if NET
        public int HeadersCountThreshold { get; }
#endif
    }

    public void ReadRequestHeaders(HttpRequestMessage request, List<KeyValuePair<string, string>>? destination)
    {
        if (destination is null)
        {
            return;
        }

        var state = _state.Current;
        ReadHeaders(request.Headers, state.RequestHeadersToLog, destination, state);
        if (state.LogContentHeaders && request.Content is not null)
        {
            ReadHeaders(request.Content.Headers, state.RequestHeadersToLog, destination, state);
        }
    }

    public void ReadResponseHeaders(HttpResponseMessage response, List<KeyValuePair<string, string>>? destination)
    {
        if (destination is null)
        {
            return;
        }

        var state = _state.Current;
        ReadHeaders(response.Headers, state.ResponseHeadersToLog, destination, state);
        if (state.LogContentHeaders
#if !NET
            && response.Content is not null
#endif
            )
        {
            ReadHeaders(response.Content.Headers, state.ResponseHeadersToLog, destination, state);
        }
    }

    public string RedactValue(string value, DataClassification classification)
        => _redactor.Redact(value, classification);

    private void ReadHeaders(HttpHeaders headers, FrozenDictionary<string, DataClassification> headersToLog, List<KeyValuePair<string, string>> destination, State state)
    {
#if NET
        var headersCount = headers.NonValidated.Count;
        if (headersCount == 0)
        {
            return;
        }

        if (headersCount < state.HeadersCountThreshold)
        {
            // We have less headers than registered for logging, iterating over the smaller collection
            foreach (var header in headers)
            {
                if (headersToLog.TryGetValue(header.Key, out var classification))
                {
                    destination.Add(new(header.Key, _redactor.Redact(header.Value, classification)));
                }
            }

            return;
        }
#endif

        foreach (var kvp in headersToLog)
        {
            var classification = kvp.Value;
            var header = kvp.Key;

            if (headers.TryGetValues(header, out var values))
            {
                destination.Add(new(header, _redactor.Redact(values, classification)));
            }
        }
    }
}
