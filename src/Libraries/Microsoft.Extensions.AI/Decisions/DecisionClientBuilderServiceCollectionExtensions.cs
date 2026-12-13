// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.AI;
using Microsoft.Shared.DiagnosticIds;
using Microsoft.Shared.Diagnostics;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Provides extension methods for registering <see cref="IDecisionClient"/> with a <see cref="IServiceCollection"/>.</summary>
[Experimental(DiagnosticIds.Experiments.AIDecisions, UrlFormat = DiagnosticIds.UrlFormat)]
public static class DecisionClientBuilderServiceCollectionExtensions
{
    /// <summary>Registers an <see cref="IDecisionClient"/> in the <see cref="IServiceCollection"/>.</summary>
    /// <param name="serviceCollection">The <see cref="IServiceCollection"/> to which the client should be added.</param>
    /// <param name="innerClient">The inner <see cref="IDecisionClient"/> that represents the underlying backend.</param>
    /// <param name="lifetime">The service lifetime for the client. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
    /// <returns>A <see cref="DecisionClientBuilder"/> that can be used to build a pipeline around the inner client.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serviceCollection"/> or <paramref name="innerClient"/> is <see langword="null"/>.</exception>
    /// <remarks>The client is registered as a singleton service by default.</remarks>
    public static DecisionClientBuilder AddDecisionClient(
        this IServiceCollection serviceCollection,
        IDecisionClient innerClient,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
    {
        _ = Throw.IfNull(serviceCollection);
        _ = Throw.IfNull(innerClient);
        return AddDecisionClient(serviceCollection, _ => innerClient, lifetime);
    }

    /// <summary>Registers an <see cref="IDecisionClient"/> in the <see cref="IServiceCollection"/>.</summary>
    /// <param name="serviceCollection">The <see cref="IServiceCollection"/> to which the client should be added.</param>
    /// <param name="innerClientFactory">A callback that produces the inner <see cref="IDecisionClient"/> that represents the underlying backend.</param>
    /// <param name="lifetime">The service lifetime for the client. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
    /// <returns>A <see cref="DecisionClientBuilder"/> that can be used to build a pipeline around the inner client.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serviceCollection"/> or <paramref name="innerClientFactory"/> is <see langword="null"/>.</exception>
    /// <remarks>The client is registered as a singleton service by default.</remarks>
    public static DecisionClientBuilder AddDecisionClient(
        this IServiceCollection serviceCollection,
        Func<IServiceProvider, IDecisionClient> innerClientFactory,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
    {
        _ = Throw.IfNull(serviceCollection);
        _ = Throw.IfNull(innerClientFactory);

        var builder = new DecisionClientBuilder(innerClientFactory);
        serviceCollection.Add(new ServiceDescriptor(typeof(IDecisionClient), builder.Build, lifetime));
        return builder;
    }

    /// <summary>Registers a keyed <see cref="IDecisionClient"/> in the <see cref="IServiceCollection"/>.</summary>
    /// <param name="serviceCollection">The <see cref="IServiceCollection"/> to which the client should be added.</param>
    /// <param name="serviceKey">The key with which to associate the client.</param>
    /// <param name="innerClient">The inner <see cref="IDecisionClient"/> that represents the underlying backend.</param>
    /// <param name="lifetime">The service lifetime for the client. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
    /// <returns>A <see cref="DecisionClientBuilder"/> that can be used to build a pipeline around the inner client.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serviceCollection"/> or <paramref name="innerClient"/> is <see langword="null"/>.</exception>
    /// <remarks>The client is registered as a singleton service by default.</remarks>
    public static DecisionClientBuilder AddKeyedDecisionClient(
        this IServiceCollection serviceCollection,
        object? serviceKey,
        IDecisionClient innerClient,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
    {
        _ = Throw.IfNull(serviceCollection);
        _ = Throw.IfNull(innerClient);
        return AddKeyedDecisionClient(serviceCollection, serviceKey, _ => innerClient, lifetime);
    }

    /// <summary>Registers a keyed <see cref="IDecisionClient"/> in the <see cref="IServiceCollection"/>.</summary>
    /// <param name="serviceCollection">The <see cref="IServiceCollection"/> to which the client should be added.</param>
    /// <param name="serviceKey">The key with which to associate the client.</param>
    /// <param name="innerClientFactory">A callback that produces the inner <see cref="IDecisionClient"/> that represents the underlying backend.</param>
    /// <param name="lifetime">The service lifetime for the client. Defaults to <see cref="ServiceLifetime.Singleton"/>.</param>
    /// <returns>A <see cref="DecisionClientBuilder"/> that can be used to build a pipeline around the inner client.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serviceCollection"/> or <paramref name="innerClientFactory"/> is <see langword="null"/>.</exception>
    /// <remarks>The client is registered as a singleton service by default.</remarks>
    public static DecisionClientBuilder AddKeyedDecisionClient(
        this IServiceCollection serviceCollection,
        object? serviceKey,
        Func<IServiceProvider, IDecisionClient> innerClientFactory,
        ServiceLifetime lifetime = ServiceLifetime.Singleton)
    {
        _ = Throw.IfNull(serviceCollection);
        _ = Throw.IfNull(innerClientFactory);

        var builder = new DecisionClientBuilder(innerClientFactory);
        serviceCollection.Add(new ServiceDescriptor(typeof(IDecisionClient), serviceKey, factory: (services, serviceKey) => builder.Build(services), lifetime));
        return builder;
    }
}
