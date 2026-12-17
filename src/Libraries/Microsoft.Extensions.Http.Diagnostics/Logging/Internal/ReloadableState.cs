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
internal sealed class ReloadableState<T> : IDisposable
    where T : class
{
    private readonly IDisposable? _optionsChangeRegistration;
    private volatile bool _disposed;
    private T _current;

    public ReloadableState(IOptionsMonitor<LoggingOptions> optionsMonitor, Func<LoggingOptions, T> createState, string? serviceKey = null)
    {
        _current = createState(optionsMonitor.GetKeyedOrCurrent(serviceKey));

        // Rebuild the snapshot when the options for this instance change. The callback receives the
        // name of the changed options instance, so keyed instances only rebuild for their own client.
        _optionsChangeRegistration = optionsMonitor.OnChange((_, name) =>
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _optionsChangeRegistration?.Dispose();
    }
}
