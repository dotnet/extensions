// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.Extensions.AI;

public class DecisionClientDependencyInjectionPatterns
{
    private IServiceCollection ServiceCollection { get; } = new ServiceCollection();

    [Fact]
    public void CanRegisterSingletonUsingFactory()
    {
        // Arrange/Act
        ServiceCollection.AddDecisionClient(services => new TestDecisionClient { Services = services })
            .UseSingletonMiddleware();

        // Assert
        var services = ServiceCollection.BuildServiceProvider();
        using var scope1 = services.CreateScope();
        using var scope2 = services.CreateScope();

        var instance1 = scope1.ServiceProvider.GetRequiredService<IDecisionClient>();
        var instance1Copy = scope1.ServiceProvider.GetRequiredService<IDecisionClient>();
        var instance2 = scope2.ServiceProvider.GetRequiredService<IDecisionClient>();

        // Each scope gets the same instance, because it's singleton
        var instance = Assert.IsType<SingletonMiddleware>(instance1);
        Assert.Same(instance, instance1Copy);
        Assert.Same(instance, instance2);
        Assert.IsType<TestDecisionClient>(instance.InnerClient);
    }

    [Fact]
    public void CanRegisterSingletonUsingSharedInstance()
    {
        // Arrange/Act
        using var singleton = new TestDecisionClient();
        ServiceCollection.AddDecisionClient(singleton)
            .UseSingletonMiddleware();

        // Assert
        var services = ServiceCollection.BuildServiceProvider();
        using var scope1 = services.CreateScope();
        using var scope2 = services.CreateScope();

        var instance1 = scope1.ServiceProvider.GetRequiredService<IDecisionClient>();
        var instance1Copy = scope1.ServiceProvider.GetRequiredService<IDecisionClient>();
        var instance2 = scope2.ServiceProvider.GetRequiredService<IDecisionClient>();

        // Each scope gets the same instance, because it's singleton
        var instance = Assert.IsType<SingletonMiddleware>(instance1);
        Assert.Same(instance, instance1Copy);
        Assert.Same(instance, instance2);
        Assert.IsType<TestDecisionClient>(instance.InnerClient);
    }

    [Fact]
    public void CanRegisterKeyedSingletonUsingFactory()
    {
        // Arrange/Act
        ServiceCollection.AddKeyedDecisionClient("mykey", services => new TestDecisionClient { Services = services })
            .UseSingletonMiddleware();

        // Assert
        var services = ServiceCollection.BuildServiceProvider();
        using var scope1 = services.CreateScope();
        using var scope2 = services.CreateScope();

        Assert.Null(services.GetService<IDecisionClient>());

        var instance1 = scope1.ServiceProvider.GetRequiredKeyedService<IDecisionClient>("mykey");
        var instance1Copy = scope1.ServiceProvider.GetRequiredKeyedService<IDecisionClient>("mykey");
        var instance2 = scope2.ServiceProvider.GetRequiredKeyedService<IDecisionClient>("mykey");

        // Each scope gets the same instance, because it's singleton
        var instance = Assert.IsType<SingletonMiddleware>(instance1);
        Assert.Same(instance, instance1Copy);
        Assert.Same(instance, instance2);
        Assert.IsType<TestDecisionClient>(instance.InnerClient);
    }

    [Fact]
    public void CanRegisterKeyedSingletonUsingSharedInstance()
    {
        // Arrange/Act
        using var singleton = new TestDecisionClient();
        ServiceCollection.AddKeyedDecisionClient("mykey", singleton)
            .UseSingletonMiddleware();

        // Assert
        var services = ServiceCollection.BuildServiceProvider();
        using var scope1 = services.CreateScope();
        using var scope2 = services.CreateScope();

        Assert.Null(services.GetService<IDecisionClient>());

        var instance1 = scope1.ServiceProvider.GetRequiredKeyedService<IDecisionClient>("mykey");
        var instance1Copy = scope1.ServiceProvider.GetRequiredKeyedService<IDecisionClient>("mykey");
        var instance2 = scope2.ServiceProvider.GetRequiredKeyedService<IDecisionClient>("mykey");

        // Each scope gets the same instance, because it's singleton
        var instance = Assert.IsType<SingletonMiddleware>(instance1);
        Assert.Same(instance, instance1Copy);
        Assert.Same(instance, instance2);
        Assert.IsType<TestDecisionClient>(instance.InnerClient);
    }

    [Fact]
    public void AddDecisionClient_InvalidArgs_Throws()
    {
        using var client = new TestDecisionClient();
        Assert.Throws<ArgumentNullException>("serviceCollection", () => ((IServiceCollection)null!).AddDecisionClient(client));
        Assert.Throws<ArgumentNullException>("serviceCollection", () => ((IServiceCollection)null!).AddDecisionClient(_ => client));
        Assert.Throws<ArgumentNullException>("innerClient", () => ServiceCollection.AddDecisionClient((IDecisionClient)null!));
        Assert.Throws<ArgumentNullException>("innerClientFactory", () => ServiceCollection.AddDecisionClient((Func<IServiceProvider, IDecisionClient>)null!));
        Assert.Throws<ArgumentNullException>("serviceCollection", () => ((IServiceCollection)null!).AddKeyedDecisionClient("key", client));
        Assert.Throws<ArgumentNullException>("serviceCollection", () => ((IServiceCollection)null!).AddKeyedDecisionClient("key", _ => client));
        Assert.Throws<ArgumentNullException>("innerClient", () => ServiceCollection.AddKeyedDecisionClient("key", (IDecisionClient)null!));
        Assert.Throws<ArgumentNullException>("innerClientFactory", () => ServiceCollection.AddKeyedDecisionClient("key", (Func<IServiceProvider, IDecisionClient>)null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void AddDecisionClient_RegistersExpectedLifetime(ServiceLifetime? lifetime)
    {
        ServiceCollection sc = new();
        ServiceLifetime expectedLifetime = lifetime ?? ServiceLifetime.Singleton;
        DecisionClientBuilder builder = lifetime.HasValue
            ? sc.AddDecisionClient(services => new TestDecisionClient(), lifetime.Value)
            : sc.AddDecisionClient(services => new TestDecisionClient());

        ServiceDescriptor sd = Assert.Single(sc);
        Assert.Equal(typeof(IDecisionClient), sd.ServiceType);
        Assert.False(sd.IsKeyedService);
        Assert.Null(sd.ImplementationInstance);
        Assert.NotNull(sd.ImplementationFactory);
        Assert.IsType<TestDecisionClient>(sd.ImplementationFactory(null!));
        Assert.Equal(expectedLifetime, sd.Lifetime);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public void AddKeyedDecisionClient_RegistersExpectedLifetime(ServiceLifetime? lifetime)
    {
        ServiceCollection sc = new();
        ServiceLifetime expectedLifetime = lifetime ?? ServiceLifetime.Singleton;
        DecisionClientBuilder builder = lifetime.HasValue
            ? sc.AddKeyedDecisionClient("key", services => new TestDecisionClient(), lifetime.Value)
            : sc.AddKeyedDecisionClient("key", services => new TestDecisionClient());

        ServiceDescriptor sd = Assert.Single(sc);
        Assert.Equal(typeof(IDecisionClient), sd.ServiceType);
        Assert.True(sd.IsKeyedService);
        Assert.Equal("key", sd.ServiceKey);
        Assert.Null(sd.KeyedImplementationInstance);
        Assert.NotNull(sd.KeyedImplementationFactory);
        Assert.IsType<TestDecisionClient>(sd.KeyedImplementationFactory(null!, null!));
        Assert.Equal(expectedLifetime, sd.Lifetime);
    }

    [Fact]
    public void AddKeyedDecisionClient_WorksWithNullServiceKey()
    {
        ServiceCollection sc = new();
        sc.AddKeyedDecisionClient(null, _ => new TestDecisionClient());

        ServiceDescriptor sd = Assert.Single(sc);
        Assert.Equal(typeof(IDecisionClient), sd.ServiceType);
        Assert.False(sd.IsKeyedService);
        Assert.Null(sd.ServiceKey);
        Assert.Null(sd.ImplementationInstance);
        Assert.NotNull(sd.ImplementationFactory);
        Assert.IsType<TestDecisionClient>(sd.ImplementationFactory(null!));
        Assert.Equal(ServiceLifetime.Singleton, sd.Lifetime);
    }

    public class SingletonMiddleware(IDecisionClient inner, IServiceProvider services) : DelegatingDecisionClient(inner)
    {
        public new IDecisionClient InnerClient => base.InnerClient;
        public IServiceProvider Services => services;
    }
}
