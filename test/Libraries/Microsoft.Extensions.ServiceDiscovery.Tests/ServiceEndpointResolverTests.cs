// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.ServiceDiscovery.Http;
using Microsoft.Extensions.ServiceDiscovery.Internal;
using Xunit;

namespace Microsoft.Extensions.ServiceDiscovery.Tests;

/// <summary>
/// Tests for <see cref="ServiceEndpointWatcherFactory"/> and <see cref="ServiceEndpointWatcher"/>.
/// </summary>
public class ServiceEndpointResolverTests
{
    [Fact]
    public void ResolveServiceEndpoint_NoProvidersConfigured_Throws()
    {
        var services = new ServiceCollection()
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var resolverFactory = services.GetRequiredService<ServiceEndpointWatcherFactory>();
        var exception = Assert.Throws<InvalidOperationException>(() => resolverFactory.CreateWatcher("https://basket"));
        Assert.Equal("No provider which supports the provided service name, 'https://basket', has been configured.", exception.Message);
    }

    [Fact]
    public async Task ServiceEndpointResolver_NoProvidersConfigured_Throws()
    {
        var services = new ServiceCollection()
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var watcher = new ServiceEndpointWatcher([], NullLogger.Instance, "foo", TimeProvider.System, Options.Options.Create(new ServiceDiscoveryOptions()));
        var exception = Assert.Throws<InvalidOperationException>(watcher.Start);
        Assert.Equal("No service endpoint providers are configured.", exception.Message);
        exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await watcher.GetEndpointsAsync());
        Assert.Equal("No service endpoint providers are configured.", exception.Message);
    }

    [Fact]
    public void ResolveServiceEndpoint_NullServiceName_Throws()
    {
        var services = new ServiceCollection()
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var resolverFactory = services.GetRequiredService<ServiceEndpointWatcherFactory>();
        Assert.Throws<ArgumentNullException>(() => resolverFactory.CreateWatcher(null!));
    }

    [Fact]
    public async Task AddServiceDiscovery_NoProviders_Throws()
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddHttpClient("foo", c => c.BaseAddress = new("http://foo")).AddServiceDiscovery();
        var services = serviceCollection.BuildServiceProvider();
        var client = services.GetRequiredService<IHttpClientFactory>().CreateClient("foo");
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await client.GetStringAsync("/"));
        Assert.Equal("No provider which supports the provided service name, 'http://foo', has been configured.", exception.Message);
    }

    private sealed class FakeEndpointResolverProvider(Func<ServiceEndpointQuery, (bool Result, IServiceEndpointProvider? Resolver)> createResolverDelegate) : IServiceEndpointProviderFactory
    {
#pragma warning disable CS0436 // Type conflicts with imported type
        public bool TryCreateProvider(ServiceEndpointQuery query, [NotNullWhen(true)] out IServiceEndpointProvider? resolver)
#pragma warning restore CS0436 // Type conflicts with imported type
        {
            bool result;
            (result, resolver) = createResolverDelegate(query);
            return result;
        }
    }

    private sealed class FakeEndpointResolver(Func<IServiceEndpointBuilder, CancellationToken, ValueTask> resolveAsync, Func<ValueTask> disposeAsync) : IServiceEndpointProvider
    {
        public ValueTask PopulateAsync(IServiceEndpointBuilder endpoints, CancellationToken cancellationToken) => resolveAsync(endpoints, cancellationToken);
        public ValueTask DisposeAsync() => disposeAsync();
    }

    [Fact]
    public async Task ResolveServiceEndpoint()
    {
        var cts = new[] { new CancellationTokenSource() };
        var innerResolver = new FakeEndpointResolver(
            resolveAsync: (collection, ct) =>
            {
                collection.AddChangeToken(new CancellationChangeToken(cts[0].Token));
                collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.1"), 8080)));

                if (cts[0].Token.IsCancellationRequested)
                {
                    cts[0] = new();
                    collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.2"), 8888)));
                }
                return default;
            },
            disposeAsync: () => default);
        var resolverProvider = new FakeEndpointResolverProvider(name => (true, innerResolver));
        var services = new ServiceCollection()
            .AddSingleton<IServiceEndpointProviderFactory>(resolverProvider)
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var watcherFactory = services.GetRequiredService<ServiceEndpointWatcherFactory>();

        ServiceEndpointWatcher watcher;
        await using ((watcher = watcherFactory.CreateWatcher("http://basket")).ConfigureAwait(false))
        {
            Assert.NotNull(watcher);
            var initialResult = await watcher.GetEndpointsAsync(CancellationToken.None);
            Assert.NotNull(initialResult);
            var sep = Assert.Single(initialResult.Endpoints);
            var ip = Assert.IsType<IPEndPoint>(sep.EndPoint);
            Assert.Equal(IPAddress.Parse("127.1.1.1"), ip.Address);
            Assert.Equal(8080, ip.Port);

            var tcs = new TaskCompletionSource<ServiceEndpointResolverResult>();
            watcher.OnEndpointsUpdated = tcs.SetResult;
            Assert.False(tcs.Task.IsCompleted);

            cts[0].Cancel();
            var resolverResult = await tcs.Task;
            Assert.NotNull(resolverResult);
            Assert.True(resolverResult.ResolvedSuccessfully);
            Assert.Equal(2, resolverResult.EndpointSource.Endpoints.Count);
            var endpoints = resolverResult.EndpointSource.Endpoints.Select(ep => ep.EndPoint).OfType<IPEndPoint>().ToList();
            endpoints.Sort((l, r) => l.Port - r.Port);
            Assert.Equal(new IPEndPoint(IPAddress.Parse("127.1.1.1"), 8080), endpoints[0]);
            Assert.Equal(new IPEndPoint(IPAddress.Parse("127.1.1.2"), 8888), endpoints[1]);
        }
    }

    [Fact]
    public async Task ResolveServiceEndpointOneShot()
    {
        var cts = new[] { new CancellationTokenSource() };
        var innerResolver = new FakeEndpointResolver(
            resolveAsync: (collection, ct) =>
            {
                collection.AddChangeToken(new CancellationChangeToken(cts[0].Token));
                collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.1"), 8080)));

                if (cts[0].Token.IsCancellationRequested)
                {
                    cts[0] = new();
                    collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.2"), 8888)));
                }
                return default;
            },
            disposeAsync: () => default);
        var resolverProvider = new FakeEndpointResolverProvider(name => (true, innerResolver));
        var services = new ServiceCollection()
            .AddSingleton<IServiceEndpointProviderFactory>(resolverProvider)
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var resolver = services.GetRequiredService<ServiceEndpointResolver>();

        Assert.NotNull(resolver);
        var initialResult = await resolver.GetEndpointsAsync("http://basket", CancellationToken.None);
        Assert.NotNull(initialResult);
        var sep = Assert.Single(initialResult.Endpoints);
        var ip = Assert.IsType<IPEndPoint>(sep.EndPoint);
        Assert.Equal(IPAddress.Parse("127.1.1.1"), ip.Address);
        Assert.Equal(8080, ip.Port);

        await services.DisposeAsync();
    }

    [Fact]
    public async Task ResolveHttpServiceEndpointOneShot()
    {
        var cts = new[] { new CancellationTokenSource() };
        var innerResolver = new FakeEndpointResolver(
            resolveAsync: (collection, ct) =>
            {
                collection.AddChangeToken(new CancellationChangeToken(cts[0].Token));
                collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.1"), 8080)));

                if (cts[0].Token.IsCancellationRequested)
                {
                    cts[0] = new();
                    collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.2"), 8888)));
                }
                return default;
            },
            disposeAsync: () => default);
        var fakeResolverProvider = new FakeEndpointResolverProvider(name => (true, innerResolver));
        var services = new ServiceCollection()
            .AddSingleton<IServiceEndpointProviderFactory>(fakeResolverProvider)
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var resolverProvider = services.GetRequiredService<ServiceEndpointWatcherFactory>();
        await using var resolver = new HttpServiceEndpointResolver(resolverProvider, services, TimeProvider.System);

        Assert.NotNull(resolver);
        var httpRequest = new HttpRequestMessage(HttpMethod.Get, "http://basket");
        var endpoint = await resolver.GetEndpointAsync(httpRequest, CancellationToken.None);
        Assert.NotNull(endpoint);
        var ip = Assert.IsType<IPEndPoint>(endpoint.EndPoint);
        Assert.Equal(IPAddress.Parse("127.1.1.1"), ip.Address);
        Assert.Equal(8080, ip.Port);

        await services.DisposeAsync();
    }

    [Fact]
    public async Task ResolveServiceEndpoint_ThrowOnReload()
    {
        var sem = new SemaphoreSlim(0);
        var cts = new[] { new CancellationTokenSource() };
        var throwOnNextResolve = new[] { false };
        var innerResolver = new FakeEndpointResolver(
            resolveAsync: async (collection, ct) =>
            {
                await sem.WaitAsync(ct).ConfigureAwait(false);
                if (cts[0].IsCancellationRequested)
                {
                    // Always be sure to have a fresh token.
                    cts[0] = new();
                }

                if (throwOnNextResolve[0])
                {
                    throwOnNextResolve[0] = false;
                    throw new InvalidOperationException("throwing");
                }

                collection.AddChangeToken(new CancellationChangeToken(cts[0].Token));
                collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.1"), 8080)));
            },
            disposeAsync: () => default);
        var resolverProvider = new FakeEndpointResolverProvider(name => (true, innerResolver));
        var services = new ServiceCollection()
            .AddSingleton<IServiceEndpointProviderFactory>(resolverProvider)
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var watcherFactory = services.GetRequiredService<ServiceEndpointWatcherFactory>();

        ServiceEndpointWatcher watcher;
        await using ((watcher = watcherFactory.CreateWatcher("http://basket")).ConfigureAwait(false))
        {
            Assert.NotNull(watcher);
            var initialEndpointsTask = watcher.GetEndpointsAsync(CancellationToken.None);
            sem.Release(1);
            var initialEndpoints = await initialEndpointsTask;
            Assert.NotNull(initialEndpoints);
            Assert.Single(initialEndpoints.Endpoints);

            // Tell the resolver to throw on the next resolve call and then trigger a reload.
            throwOnNextResolve[0] = true;
            cts[0].Cancel();

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                var resolveTask = watcher.GetEndpointsAsync(CancellationToken.None);
                sem.Release(1);
                await resolveTask.ConfigureAwait(false);
            });

            Assert.Equal("throwing", exception.Message);

            var channel = Channel.CreateUnbounded<ServiceEndpointResolverResult>();
            watcher.OnEndpointsUpdated = result => channel.Writer.TryWrite(result);

            do
            {
                cts[0].Cancel();
                sem.Release(1);
                var resolveTask = watcher.GetEndpointsAsync(CancellationToken.None);
                await resolveTask;
                var next = await channel.Reader.ReadAsync(CancellationToken.None);
                if (next.ResolvedSuccessfully)
                {
                    break;
                }
            } while (true);

            var task = watcher.GetEndpointsAsync(CancellationToken.None);
            sem.Release(1);
            var result = await task;
            Assert.NotSame(initialEndpoints, result);
            var sep = Assert.Single(result.Endpoints);
            var ip = Assert.IsType<IPEndPoint>(sep.EndPoint);
            Assert.Equal(IPAddress.Parse("127.1.1.1"), ip.Address);
            Assert.Equal(8080, ip.Port);
        }
    }

    [Fact]
    public async Task DisposeDuringBackgroundRefresh_DoesNotLogResolutionFailed()
    {
        var logProvider = new CollectingLoggerProvider();
        var changeTokenSource = new CancellationTokenSource();
        var refreshStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var innerResolver = new FakeEndpointResolver(
            resolveAsync: async (collection, ct) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    collection.AddChangeToken(new CancellationChangeToken(changeTokenSource.Token));
                    collection.Endpoints.Add(ServiceEndpoint.Create(new IPEndPoint(IPAddress.Parse("127.1.1.1"), 8080)));
                    return;
                }

                refreshStarted.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            },
            disposeAsync: () => default);
        var resolverProvider = new FakeEndpointResolverProvider(name => (true, innerResolver));
        var services = new ServiceCollection()
            .AddSingleton<ILoggerProvider>(logProvider)
            .AddSingleton<IServiceEndpointProviderFactory>(resolverProvider)
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var watcherFactory = services.GetRequiredService<ServiceEndpointWatcherFactory>();

        ServiceEndpointWatcher watcher;
        await using ((watcher = watcherFactory.CreateWatcher("http://basket")).ConfigureAwait(false))
        {
            var initialEndpoints = await watcher.GetEndpointsAsync(CancellationToken.None);
            Assert.Single(initialEndpoints.Endpoints);

            // Trigger a background refresh via the change token, then dispose
            // the watcher while the refresh is waiting on the token.
            changeTokenSource.Cancel();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await refreshStarted.Task.WaitAsync(timeout.Token);
        }

        // Disposal cancelled the refresh; that cancellation must not be
        // logged as a resolution error (EventId 4, ResolutionFailed).
        Assert.DoesNotContain(logProvider.Entries, entry => entry.Level == LogLevel.Error);
        Assert.DoesNotContain(logProvider.Entries, entry => entry.EventId.Id == 4);
    }

    [Fact]
    public async Task RefreshThrows_LogsResolutionFailed()
    {
        var logProvider = new CollectingLoggerProvider();
        var innerResolver = new FakeEndpointResolver(
            resolveAsync: async (collection, ct) =>
            {
                await Task.CompletedTask.ConfigureAwait(false);
                throw new InvalidOperationException("throwing");
            },
            disposeAsync: () => default);
        var resolverProvider = new FakeEndpointResolverProvider(name => (true, innerResolver));
        var services = new ServiceCollection()
            .AddSingleton<ILoggerProvider>(logProvider)
            .AddSingleton<IServiceEndpointProviderFactory>(resolverProvider)
            .AddServiceDiscoveryCore()
            .BuildServiceProvider();
        var watcherFactory = services.GetRequiredService<ServiceEndpointWatcherFactory>();

        var watcher = watcherFactory.CreateWatcher("http://basket");
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await watcher.GetEndpointsAsync(CancellationToken.None));
        Assert.Equal("throwing", exception.Message);
        await watcher.DisposeAsync();

        // A genuine provider failure must still be logged as an error.
        Assert.Contains(logProvider.Entries, entry => entry.Level == LogLevel.Error && entry.EventId.Id == 4);
    }

    private sealed class CollectingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, EventId EventId, string Message, Exception? Exception)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CollectingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CollectingLogger(CollectingLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (provider.Entries)
                {
                    provider.Entries.Add((logLevel, eventId, formatter(state, exception), exception));
                }
            }
        }
    }
}
