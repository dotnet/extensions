// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.Http.Logging.Internal;

/// <summary>
/// Holds an immutable snapshot of options-derived state, rebuilt whenever
/// the underlying <see cref="LoggingOptions"/> change.
/// A single shared implementation so <see cref="HttpClientLogger"/>, <see cref="HttpHeadersReader"/>
/// and <see cref="HttpRequestReader"/> don't each duplicate the reload plumbing,
/// while a single request always observes a consistent set of settings.
/// </summary>
/// <typeparam name="T">The immutable snapshot type.</typeparam>
internal sealed class ReloadableState<T>
    where T : class
{
    private T _current;

    public ReloadableState(IOptionsMonitor<LoggingOptions> optionsMonitor, Func<LoggingOptions, T> createState, string? serviceKey = null)
    {
        _current = createState(optionsMonitor.GetKeyedOrCurrent(serviceKey));

        // Rebuild the snapshot when the options for this instance change. The callback receives the
        // name of the changed options instance, so keyed instances only rebuild for their own client.
        // The registration is intentionally not kept for disposal: the consumers of this type are
        // DI singletons whose lifetime is tied to the singleton IOptionsMonitor, so the subscription
        // lives exactly as long as it is needed (same pattern as NamedOptionsCache in
        // Microsoft.Extensions.Http.Resilience). Making these types IDisposable instead would
        // trigger CA2000 at every direct instantiation in tests and benchmarks.
        _ = optionsMonitor.OnChange((_, name) =>
        {
            if (name == (serviceKey ?? Options.Options.DefaultName))
            {
                Volatile.Write(ref _current, createState(optionsMonitor.GetKeyedOrCurrent(serviceKey)));
            }
        });
    }

    public ReloadableState(T initialState)
    {
        _current = initialState;
    }

    public T Current => Volatile.Read(ref _current);
}
