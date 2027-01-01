// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.Extensions.AI;

public class ConfigureOptionsDecisionClientTests
{
    [Fact]
    public void ConfigureOptionsDecisionClient_InvalidArgs_Throws()
    {
        Assert.Throws<ArgumentNullException>("innerClient", () => new ConfigureOptionsDecisionClient(null!, _ => { }));
        Assert.Throws<ArgumentNullException>("configure", () => new ConfigureOptionsDecisionClient(new TestDecisionClient(), null!));
    }

    [Fact]
    public void ConfigureOptions_InvalidArgs_Throws()
    {
        using var innerClient = new TestDecisionClient();
        var builder = innerClient.AsBuilder();
        Assert.Throws<ArgumentNullException>("builder", () => ((DecisionClientBuilder)null!).ConfigureOptions(_ => { }));
        Assert.Throws<ArgumentNullException>("configure", () => builder.ConfigureOptions(null!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfigureOptions_ReturnedInstancePassedToNextClient(bool nullProvidedOptions)
    {
        DecisionOptions? providedOptions = nullProvidedOptions ? null : new() { ModelId = "test" };
        DecisionOptions? returnedOptions = null;
        DecisionRequest expectedRequest = CreateRequest();
        DecisionResponse expectedResponse = new DecisionResponse([new BinaryDecisionAnswer("binary", 0.75)]);
        using CancellationTokenSource cts = new();

        using IDecisionClient innerClient = new TestDecisionClient
        {
            GetDecisionAsyncCallback = (request, options, cancellationToken) =>
            {
                Assert.Same(expectedRequest, request);
                Assert.Same(returnedOptions, options);
                Assert.Equal(cts.Token, cancellationToken);
                return Task.FromResult(expectedResponse);
            },
        };

        using var client = innerClient
            .AsBuilder()
            .ConfigureOptions(options =>
            {
                Assert.NotSame(providedOptions, options);
                if (nullProvidedOptions)
                {
                    Assert.Null(options.ModelId);
                }
                else
                {
                    Assert.Equal(providedOptions!.ModelId, options.ModelId);
                }

                returnedOptions = options;
            })
            .Build();

        var response = await client.GetDecisionAsync(expectedRequest, providedOptions, cts.Token);
        Assert.Same(expectedResponse, response);
        Assert.NotNull(returnedOptions);

        if (!nullProvidedOptions)
        {
            Assert.Equal("test", providedOptions!.ModelId);
        }
    }

    private static DecisionRequest CreateRequest() =>
        new([new BinaryDecisionQuestion("binary", "Is it urgent?", "Yes", "No")]) { State = DecisionTypedTestData.RequestState };
}