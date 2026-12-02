// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Xunit;
using static Microsoft.Extensions.AI.DecisionTypedTestData;

namespace Microsoft.Extensions.AI;

public class DecisionClientBuilderTests
{
    [Fact]
    public void PassesServiceProviderToFactories()
    {
        var expectedServiceProvider = new ServiceCollection().BuildServiceProvider();
        using TestDecisionClient expectedInnerClient = new();
        using TestDecisionClient expectedOuterClient = new();

        var builder = new DecisionClientBuilder(services =>
        {
            Assert.Same(expectedServiceProvider, services);
            return expectedInnerClient;
        });

        builder.Use((innerClient, serviceProvider) =>
        {
            Assert.Same(expectedServiceProvider, serviceProvider);
            Assert.Same(expectedInnerClient, innerClient);
            return expectedOuterClient;
        });

        Assert.Same(expectedOuterClient, builder.Build(expectedServiceProvider));
    }

    [Fact]
    public void BuildsPipelineInOrderAdded()
    {
        // Arrange
        using TestDecisionClient expectedInnerClient = new();
        var builder = new DecisionClientBuilder(expectedInnerClient);

        builder.Use(next => new InnerClientCapturingDecisionClient("First", next));
        builder.Use(next => new InnerClientCapturingDecisionClient("Second", next));
        builder.Use(next => new InnerClientCapturingDecisionClient("Third", next));

        // Act
        var first = (InnerClientCapturingDecisionClient)builder.Build();

        // Assert
        Assert.Equal("First", first.Name);
        var second = (InnerClientCapturingDecisionClient)first.InnerClient;
        Assert.Equal("Second", second.Name);
        var third = (InnerClientCapturingDecisionClient)second.InnerClient;
        Assert.Equal("Third", third.Name);
        Assert.Same(expectedInnerClient, third.InnerClient);
    }

    [Fact]
    public void DoesNotAcceptNullInnerService()
    {
        Assert.Throws<ArgumentNullException>("innerClient", () => new DecisionClientBuilder((IDecisionClient)null!));
        Assert.Throws<ArgumentNullException>("innerClient", () => ((IDecisionClient)null!).AsBuilder());
    }

    [Fact]
    public void DoesNotAcceptNullFactories()
    {
        using TestDecisionClient innerClient = new();
        DecisionClientBuilder builder = new(innerClient);

        Assert.Throws<ArgumentNullException>("innerClientFactory", () => new DecisionClientBuilder((Func<IServiceProvider, IDecisionClient>)null!));
        Assert.Throws<ArgumentNullException>("clientFactory", () => builder.Use((Func<IDecisionClient, IDecisionClient>)null!));
        Assert.Throws<ArgumentNullException>("clientFactory", () => builder.Use((Func<IDecisionClient, IServiceProvider, IDecisionClient>)null!));
    }

    [Fact]
    public void DoesNotAllowFactoriesToReturnNull()
    {
        using var innerClient = new TestDecisionClient();
        DecisionClientBuilder builder = new(innerClient);
        builder.Use(_ => null!);
        var ex = Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Contains("entry at index 0", ex.Message);
    }

    [Fact]
    public void UsesEmptyServiceProviderWhenNoServicesProvided()
    {
        using var innerClient = new TestDecisionClient();
        DecisionClientBuilder builder = new(innerClient);
        builder.Use((innerClient, serviceProvider) =>
        {
            Assert.Null(serviceProvider.GetService(typeof(object)));

            var keyedServiceProvider = Assert.IsAssignableFrom<IKeyedServiceProvider>(serviceProvider);
            Assert.Null(keyedServiceProvider.GetKeyedService(typeof(object), "key"));
            Assert.Throws<InvalidOperationException>(() => keyedServiceProvider.GetRequiredKeyedService(typeof(object), "key"));

            return innerClient;
        });
        builder.Build();
    }

    [Fact]
    public async Task TypedExtensionsWorkOverBuiltPipeline()
    {
        var collector = new FakeLogCollector();
        using ILoggerFactory loggerFactory = LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(collector)).SetMinimumLevel(LogLevel.Debug));
        DecisionOptions? receivedOptions = null;
        int callCount = 0;

        using var innerClient = new TestDecisionClient
        {
            GetDecisionAsyncCallback = (request, options, cancellationToken) =>
            {
                callCount++;
                receivedOptions = options;
                return Task.FromResult(CreateTypedDefinitionResponse(request));
            },
        };

        using IDecisionClient client = innerClient
            .AsBuilder()
            .UseLogging(loggerFactory)
            .ConfigureOptions(options => options.ModelId ??= "default-model")
            .Build();

        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();

        DecisionResponse<TypedDecisionResult> response = await client.GetDecisionAsync(new TypedDecisionState("I was charged twice."), definition);
        Assert.Equal(TicketCategory.Technical, response.Result.Category);
        Assert.Equal(0.25, response.Result.RefundRequestProbability);
        Assert.Equal("default-model", receivedOptions?.ModelId);

        AIFunction function = definition.AsAIFunction<TypedDecisionState>(client);
        JsonElement output = Assert.IsType<JsonElement>(await function.InvokeAsync(new()
        {
            ["state"] = JsonSerializer.SerializeToElement(new TypedDecisionState("Please refund me."), DecisionTestJsonContext.Default.TypedDecisionState),
        }));
        Assert.Equal("Technical", output.GetProperty("category").GetString());
        Assert.Equal("default-model", receivedOptions?.ModelId);

        Assert.Equal(2, callCount);
        Assert.Equal(4, collector.GetSnapshot().Count);
    }

    private sealed class InnerClientCapturingDecisionClient(string name, IDecisionClient innerClient) : DelegatingDecisionClient(innerClient)
    {
#pragma warning disable S3604 // False positive: Member initializer values should not be redundant
        public string Name { get; } = name;
#pragma warning restore S3604
        public new IDecisionClient InnerClient => base.InnerClient;
    }
}
