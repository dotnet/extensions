// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace Microsoft.Extensions.AI;

public class LoggingDecisionClientTests
{
    [Fact]
    public void LoggingDecisionClient_InvalidArgs_Throws()
    {
        using var innerClient = new TestDecisionClient();
        Assert.Throws<ArgumentNullException>("innerClient", () => new LoggingDecisionClient(null!, NullLogger.Instance));
        Assert.Throws<ArgumentNullException>("logger", () => new LoggingDecisionClient(innerClient, null!));
        Assert.Throws<ArgumentNullException>("builder", () => ((DecisionClientBuilder)null!).UseLogging());

        using var client = new LoggingDecisionClient(innerClient, NullLogger.Instance);
        Assert.Throws<ArgumentNullException>("value", () => client.JsonSerializerOptions = null!);
    }

    [Fact]
    public void UseLogging_AvoidsInjectingNopClient()
    {
        using var innerClient = new TestDecisionClient();

        Assert.Null(innerClient.AsBuilder().UseLogging(NullLoggerFactory.Instance).Build().GetService(typeof(LoggingDecisionClient)));
        Assert.Same(innerClient, innerClient.AsBuilder().UseLogging(NullLoggerFactory.Instance).Build().GetService(typeof(IDecisionClient)));

        using var factory = LoggerFactory.Create(b => b.AddFakeLogging());
        Assert.NotNull(innerClient.AsBuilder().UseLogging(factory).Build().GetService(typeof(LoggingDecisionClient)));

        ServiceCollection c = new();
        c.AddFakeLogging();
        var services = c.BuildServiceProvider();
        Assert.NotNull(innerClient.AsBuilder().UseLogging().Build(services).GetService(typeof(LoggingDecisionClient)));
        Assert.NotNull(innerClient.AsBuilder().UseLogging(null).Build(services).GetService(typeof(LoggingDecisionClient)));
        Assert.Null(innerClient.AsBuilder().UseLogging(NullLoggerFactory.Instance).Build(services).GetService(typeof(LoggingDecisionClient)));
    }

    [Fact]
    public void UseLogging_ResolvesLoggerFactoryPerBuild()
    {
        using var innerClient = new TestDecisionClient();
        var builder = innerClient.AsBuilder().UseLogging();

        ServiceCollection nullLoggingServices = new();
        nullLoggingServices.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        using var nullServices = nullLoggingServices.BuildServiceProvider();
        Assert.Null(builder.Build(nullServices).GetService(typeof(LoggingDecisionClient)));

        ServiceCollection fakeLoggingServices = new();
        fakeLoggingServices.AddFakeLogging();
        using var fakeServices = fakeLoggingServices.BuildServiceProvider();
        Assert.NotNull(builder.Build(fakeServices).GetService(typeof(LoggingDecisionClient)));
    }

    [Fact]
    public void UseLogging_InvokesConfigure()
    {
        using var innerClient = new TestDecisionClient();
        using var factory = LoggerFactory.Create(b => b.AddFakeLogging());
        LoggingDecisionClient? configured = null;

        using var client = innerClient.AsBuilder().UseLogging(factory, c => configured = c).Build();

        Assert.Same(client, configured);
    }

    [Theory]
    [InlineData(LogLevel.Trace)]
    [InlineData(LogLevel.Debug)]
    [InlineData(LogLevel.Information)]
    public async Task GetDecisionAsync_LogsInvocationAndCompletion(LogLevel level)
    {
        var collector = new FakeLogCollector();

        ServiceCollection c = new();
        c.AddLogging(b => b.AddProvider(new FakeLoggerProvider(collector)).SetMinimumLevel(level));
        var services = c.BuildServiceProvider();

        using IDecisionClient innerClient = new TestDecisionClient
        {
            GetDecisionAsyncCallback = (request, options, cancellationToken) =>
                Task.FromResult(new DecisionResponse([new BinaryDecisionAnswer("binary", 0.75)]) { ModelId = "response-model" }),
        };

        using IDecisionClient client = innerClient
            .AsBuilder()
            .UseLogging()
            .Build(services);

        await client.GetDecisionAsync(
            new DecisionRequest([new BinaryDecisionQuestion("binary", "Is it urgent?", "Yes", "No")]) { Contents = [new TextContent("sensitive-content")] },
            new DecisionOptions { ModelId = "request-model" });

        var logs = collector.GetSnapshot();
        if (level is LogLevel.Trace)
        {
            Assert.Collection(logs,
                entry => Assert.True(
                    entry.Message.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} invoked:") &&
                    entry.Message.Contains("sensitive-content") &&
                    entry.Message.Contains("\"modelId\": \"request-model\"")),
                entry => Assert.True(
                    entry.Message.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} completed:") &&
                    entry.Message.Contains("\"modelId\": \"response-model\"")));
        }
        else if (level is LogLevel.Debug)
        {
            Assert.Collection(logs,
                entry => Assert.True(
                    entry.Message.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} invoked.") &&
                    !entry.Message.Contains("sensitive-content") &&
                    !entry.Message.Contains("request-model")),
                entry => Assert.True(
                    entry.Message.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} completed.") &&
                    !entry.Message.Contains("response-model")));
        }
        else
        {
            Assert.Empty(logs);
        }
    }

    [Fact]
    public async Task GetDecisionAsync_LogsCancellation()
    {
        var collector = new FakeLogCollector();
        using ILoggerFactory loggerFactory = LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(collector)).SetMinimumLevel(LogLevel.Debug));
        using CancellationTokenSource cts = new();
        cts.Cancel();

        using IDecisionClient innerClient = new TestDecisionClient
        {
            GetDecisionAsyncCallback = (request, options, cancellationToken) => Task.FromCanceled<DecisionResponse>(cancellationToken),
        };

        using IDecisionClient client = innerClient.AsBuilder().UseLogging(loggerFactory).Build();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetDecisionAsync(CreateRequest(), cancellationToken: cts.Token));

        Assert.Collection(collector.GetSnapshot(),
            entry => Assert.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} invoked.", entry.Message),
            entry => Assert.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} canceled.", entry.Message));
    }

    [Fact]
    public async Task GetDecisionAsync_LogsFailure()
    {
        var collector = new FakeLogCollector();
        using ILoggerFactory loggerFactory = LoggerFactory.Create(b => b.AddProvider(new FakeLoggerProvider(collector)).SetMinimumLevel(LogLevel.Debug));
        var expected = new InvalidOperationException("boom");

        using IDecisionClient innerClient = new TestDecisionClient
        {
            GetDecisionAsyncCallback = (request, options, cancellationToken) => throw expected,
        };

        using IDecisionClient client = innerClient.AsBuilder().UseLogging(loggerFactory).Build();

        Assert.Same(expected, await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetDecisionAsync(CreateRequest())));

        Assert.Collection(collector.GetSnapshot(),
            entry => Assert.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} invoked.", entry.Message),
            entry =>
            {
                Assert.Contains($"{nameof(IDecisionClient.GetDecisionAsync)} failed.", entry.Message);
                Assert.Equal(LogLevel.Error, entry.Level);
                Assert.Same(expected, entry.Exception);
            });
    }

    private static DecisionRequest CreateRequest() =>
        new([new BinaryDecisionQuestion("binary", "Is it urgent?", "Yes", "No")]) { State = DecisionTypedTestData.RequestState };
}