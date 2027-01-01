// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI.Evaluation.Safety;
using Xunit;

namespace Microsoft.Extensions.AI.Evaluation.Integration.Tests;

public class SafetyScoreParsingTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public async Task StringLabelIsParsedIndependentlyOfTheCurrentCulture(string cultureName)
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(cultureName);

        try
        {
            EvaluationResult result = await EvaluateViolenceAsync("2.5");

            NumericMetric metric = Assert.IsType<NumericMetric>(result.Metrics[ViolenceEvaluator.ViolenceMetricName]);
            Assert.Equal(2.5, metric.Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public async Task StringLabelWithCommaIsNotParsedAsNumber()
    {
        EvaluationResult result = await EvaluateViolenceAsync("2,5");

        StringMetric metric = Assert.IsType<StringMetric>(result.Metrics[ViolenceEvaluator.ViolenceMetricName]);
        Assert.Equal("2,5", metric.Value);
    }

    private static async Task<EvaluationResult> EvaluateViolenceAsync(string label)
    {
        string annotation = $$"""[{ "violence": "{\"label\":\"{{label}}\",\"reasoning\":\"reason\"}" }]""";
        using var chatClient = new AnnotationChatClient(annotation);

        return await new ViolenceEvaluator().EvaluateAsync(
            [new ChatMessage(ChatRole.User, "question")],
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "answer")),
            new ChatConfiguration(chatClient));
    }

    private sealed class AnnotationChatClient(string annotation) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, annotation)));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
            // Nothing to dispose.
        }
    }
}
