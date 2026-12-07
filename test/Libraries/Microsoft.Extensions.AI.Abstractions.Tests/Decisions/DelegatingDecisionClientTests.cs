// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.Extensions.AI;

public class DelegatingDecisionClientTests
{
    [Fact]
    public void RequiresInnerDecisionClient()
    {
        Assert.Throws<ArgumentNullException>("innerClient", () => new NoOpDelegatingDecisionClient(null!));
    }

    [Fact]
    public async Task GetDecisionAsyncDefaultsToInnerClientAsync()
    {
        // Arrange
        var expectedRequest = DecisionTestData.CreateRequest();
        var expectedOptions = new DecisionOptions();
        using var cts = new CancellationTokenSource();
        var expectedResult = new TaskCompletionSource<DecisionResponse>();
        var expectedResponse = DecisionTestData.CreateMixedResponse();
        using var inner = new TestDecisionClient
        {
            GetDecisionAsyncCallback = (request, options, cancellationToken) =>
            {
                Assert.Same(expectedRequest, request);
                Assert.Same(expectedOptions, options);
                Assert.Equal(cts.Token, cancellationToken);
                return expectedResult.Task;
            }
        };

        using var delegating = new NoOpDelegatingDecisionClient(inner);

        // Act
        var resultTask = delegating.GetDecisionAsync(expectedRequest, expectedOptions, cts.Token);

        // Assert
        Assert.False(resultTask.IsCompleted);
        expectedResult.SetResult(expectedResponse);
        Assert.True(resultTask.IsCompleted);
        Assert.Same(expectedResponse, await resultTask);
    }

    [Fact]
    public void GetServiceThrowsForNullType()
    {
        using var inner = new TestDecisionClient();
        using var delegating = new NoOpDelegatingDecisionClient(inner);
        Assert.Throws<ArgumentNullException>("serviceType", () => delegating.GetService(null!));
    }

    [Fact]
    public void GetServiceReturnsSelfIfCompatibleWithRequestAndKeyIsNull()
    {
        // Arrange
        using var inner = new TestDecisionClient();
        using var delegating = new NoOpDelegatingDecisionClient(inner);

        // Act
        var client = delegating.GetService<DelegatingDecisionClient>();

        // Assert
        Assert.Same(delegating, client);
    }

    [Fact]
    public void GetServiceDelegatesToInnerIfKeyIsNotNull()
    {
        // Arrange
        var expectedKey = new object();
        using var expectedResult = new TestDecisionClient();
        using var inner = new TestDecisionClient
        {
            GetServiceCallback = (_, _) => expectedResult
        };
        using var delegating = new NoOpDelegatingDecisionClient(inner);

        // Act
        var client = delegating.GetService<IDecisionClient>(expectedKey);

        // Assert
        Assert.Same(expectedResult, client);
    }

    [Fact]
    public void GetServiceDelegatesToInnerIfNotCompatibleWithRequest()
    {
        // Arrange
        var expectedResult = TimeZoneInfo.Local;
        var expectedKey = new object();
        using var inner = new TestDecisionClient
        {
            GetServiceCallback = (type, key) => type == expectedResult.GetType() && key == expectedKey
                ? expectedResult
                : throw new InvalidOperationException("Unexpected call")
        };
        using var delegating = new NoOpDelegatingDecisionClient(inner);

        // Act
        var tzi = delegating.GetService<TimeZoneInfo>(expectedKey);

        // Assert
        Assert.Same(expectedResult, tzi);
    }

    [Fact]
    public void DisposeDisposesInnerClient()
    {
        using var inner = new TestDecisionClient();
        var delegating = new NoOpDelegatingDecisionClient(inner);

        delegating.Dispose();

        Assert.True(inner.DisposeInvoked);
    }

    private sealed class NoOpDelegatingDecisionClient(IDecisionClient innerClient)
        : DelegatingDecisionClient(innerClient);
}
