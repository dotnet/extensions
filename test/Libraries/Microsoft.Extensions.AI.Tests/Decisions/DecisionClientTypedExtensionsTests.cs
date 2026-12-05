// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using static Microsoft.Extensions.AI.DecisionTypedTestData;

namespace Microsoft.Extensions.AI;

public class DecisionClientTypedExtensionsTests
{
    [Fact]
    public async Task GetDecisionAsync_BindsTypedResultAndRetainsResponse()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));
        DecisionOptions options = new() { ModelId = "model" };

        DecisionResponse<TypedDecisionResult> response = await client.GetDecisionAsync(
            new TypedDecisionState("I need a refund for a defective product."),
            definition,
            options: options);

        Assert.Equal(1, client.CallCount);
        Assert.Same(options, client.Options);
        Assert.Equal("I need a refund for a defective product.", client.LastRequest!.State!.Value.GetProperty("message").GetString());
        Assert.Empty(client.LastRequest.Contents);
        Assert.Equal(definition.Questions, client.LastRequest.Questions);
        Assert.Equal(TicketCategory.Technical, response.Result.Category);
        Assert.Equal(0.25, response.Result.RefundRequestProbability);
        Assert.Equal(1.6, response.Result.Satisfaction);
        Assert.Equal("test-model", response.ModelId);
        Assert.Equal(3, response.Answers.Count);
        Assert.Equal(
            new Dictionary<TicketCategory, double>
            {
                [TicketCategory.Billing] = 0.2,
                [TicketCategory.Technical] = 0.5,
                [TicketCategory.Account] = 0.3,
            },
            response.GetChoiceDistribution(result => result.Category));
        Assert.Throws<ArgumentException>("selector", () => response.GetChoiceDistribution(result => result.Nested.Category));
        Assert.Throws<ArgumentNullException>("response", () => ((DecisionResponse<TypedDecisionResult>)null!).GetChoiceDistribution(result => result.Category));
        Assert.Throws<ArgumentNullException>("selector", () => response.GetChoiceDistribution<TypedDecisionResult, TicketCategory>(null!));
    }

    [Fact]
    public async Task GetDecisionAsync_JsonStateOverloadSendsStateAndOptionalContents()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));
        JsonElement state = JsonSerializer.SerializeToElement(
            new TypedDecisionState("json state"),
            DecisionTestJsonContext.Default.TypedDecisionState);

        DecisionResponse<TypedDecisionResult> response = await client.GetDecisionAsync(state, definition);
        Assert.Equal(TicketCategory.Technical, response.Result.Category);
        Assert.Equal("json state", client.LastRequest!.State!.Value.GetProperty("message").GetString());
        Assert.Empty(client.LastRequest.Contents);

        _ = await client.GetDecisionAsync(state, definition, [new TextContent("supporting text")]);
        Assert.Equal("json state", client.LastRequest.State!.Value.GetProperty("message").GetString());
        Assert.Equal("supporting text", Assert.IsType<TextContent>(Assert.Single(client.LastRequest.Contents)).Text);
    }

    [Fact]
    public async Task GetDecisionAsync_SnapshotsContentsAndValidatesInputs()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));
        JsonElement state = JsonSerializer.SerializeToElement(
            new TypedDecisionState("json state"),
            DecisionTestJsonContext.Default.TypedDecisionState);
        TextContent supporting = new("supporting text");
        List<AIContent> contents = [supporting];

        _ = await client.GetDecisionAsync(state, definition, contents);
        contents.Add(new TextContent("added later"));
        Assert.Same(supporting, Assert.Single(client.LastRequest!.Contents));

        _ = await client.GetDecisionAsync(new TypedDecisionState("typed state"), definition, contents);
        Assert.Equal(new AIContent[] { supporting, contents[1] }, client.LastRequest.Contents);
        contents.Clear();
        Assert.Equal(2, client.LastRequest.Contents.Count);

        await Assert.ThrowsAsync<ArgumentException>("value", () => client.GetDecisionAsync(default, definition));
        await Assert.ThrowsAsync<ArgumentException>("value", () => client.GetDecisionAsync(state, definition, [null!]));
        await Assert.ThrowsAsync<ArgumentException>("value", () => client.GetDecisionAsync(new TypedDecisionState("x"), definition, [null!]));
        Assert.Equal(2, client.CallCount);
    }

    [Fact]
    public async Task GetDecisionAsync_SendsJsonNullState()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));

        using (JsonDocument document = JsonDocument.Parse("null"))
        {
            _ = await client.GetDecisionAsync(document.RootElement, definition);
            AssertJsonNullState(client.LastRequest!);
        }

        _ = await client.GetDecisionAsync((string?)null, definition);
        AssertJsonNullState(client.LastRequest!);

        _ = await client.GetDecisionAsync<JsonElement?, TypedDecisionResult>(null, definition);
        AssertJsonNullState(client.LastRequest!);

        Assert.Equal(3, client.CallCount);

        static void AssertJsonNullState(DecisionRequest request)
        {
            Assert.True(request.State.HasValue);
            Assert.Equal(JsonValueKind.Null, request.State.Value.ValueKind);
        }
    }

    [Fact]
    public async Task GetDecisionAsync_TypedStateOverloadCombinesStateAndContents()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));

        _ = await client.GetDecisionAsync(
            new TypedDecisionState("typed state"),
            definition,
            [new TextContent("supporting text")]);

        Assert.Equal("typed state", client.LastRequest!.State!.Value.GetProperty("message").GetString());
        Assert.Equal("supporting text", Assert.IsType<TextContent>(Assert.Single(client.LastRequest.Contents)).Text);
    }

    [Fact]
    public async Task GetDecisionAsync_StateOverloadUsesDefinitionSerializerOptions()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));

        DecisionResponse<TypedDecisionResult> response = await client.GetDecisionAsync(
            new TypedDecisionState("typed state"),
            definition,
            [new TextContent("supporting text")]);

        Assert.Equal(TicketCategory.Technical, response.Result.Category);
        Assert.Equal("typed state", client.LastRequest!.State!.Value.GetProperty("message").GetString());
        Assert.Equal("supporting text", Assert.IsType<TextContent>(Assert.Single(client.LastRequest.Contents)).Text);

        _ = await client.GetDecisionAsync("plain text", definition, contents: [new DataContent(new byte[] { 1, 2, 3 }, "image/png")]);
        Assert.Equal("plain text", client.LastRequest!.State!.Value.GetString());
        Assert.Equal("image/png", Assert.IsType<DataContent>(Assert.Single(client.LastRequest.Contents)).MediaType);

        await Assert.ThrowsAsync<NotSupportedException>(() => client.GetDecisionAsync(new UnregisteredState("x"), definition));
        await Assert.ThrowsAsync<ArgumentNullException>("client", () => ((IDecisionClient)null!).GetDecisionAsync(new TypedDecisionState("x"), definition));
        await Assert.ThrowsAsync<ArgumentNullException>("definition", () => client.GetDecisionAsync(new TypedDecisionState("x"), (DecisionDefinition<TypedDecisionResult>)null!));
        Assert.Equal(2, client.CallCount);
    }

    [Fact]
    public async Task GetDecisionAsync_ContentAsStateThrows()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));
        IEnumerable<AIContent> sequence = [new TextContent("sequence")];
        List<AIContent> list = [new TextContent("list")];
        AIContent[] array = [new TextContent("array")];

        ArgumentException exception = await Assert.ThrowsAsync<ArgumentException>("state", () => client.GetDecisionAsync(list, definition));
        Assert.Contains("DecisionRequest.Contents", exception.Message);
        await Assert.ThrowsAsync<ArgumentException>("state", () => client.GetDecisionAsync(sequence, definition));
        await Assert.ThrowsAsync<ArgumentException>("state", () => client.GetDecisionAsync(array, definition));
        await Assert.ThrowsAsync<ArgumentException>("state", () => client.GetDecisionAsync(new TextContent("single"), definition));
        await Assert.ThrowsAsync<ArgumentException>("state", () => client.GetDecisionAsync(list, definition, [new TextContent("more")]));
        await Assert.ThrowsAsync<ArgumentException>("state", () => client.GetDecisionAsync<object, TypedDecisionResult>(new TextContent("object"), definition));
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task GetDecisionAsync_ValidatesArguments()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request));
        JsonElement state = JsonSerializer.SerializeToElement(new TypedDecisionState("x"), DecisionTestJsonContext.Default.TypedDecisionState);

        await Assert.ThrowsAsync<ArgumentNullException>("client", () => ((IDecisionClient)null!).GetDecisionAsync(state, definition));
        await Assert.ThrowsAsync<ArgumentNullException>("definition", () => client.GetDecisionAsync(state, (DecisionDefinition<TypedDecisionResult>)null!));
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task GetDecisionAsync_UnansweredBoundQuestionThrowsAndExposesResponse()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request =>
        {
            DecisionResponse response = CreateTypedDefinitionResponse(request);
            response.Answers[1] = new UnansweredDecisionAnswer(request.Questions[1].Id, DecisionKind.Binary)
            {
                Reason = DecisionUnansweredReason.Refusal,
            };
            return response;
        });

        DecisionUnansweredException exception = await Assert.ThrowsAsync<DecisionUnansweredException>(() => client.GetDecisionAsync(
            new TypedDecisionState("request"),
            definition));

        Assert.Equal(["refundRequestProbability"], exception.QuestionIds);
        Assert.Contains("'refundRequestProbability'", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("'category'", exception.Message, StringComparison.Ordinal);
        UnansweredDecisionAnswer unanswered = Assert.IsType<UnansweredDecisionAnswer>(exception.Response.Answers[1]);
        Assert.Equal(DecisionUnansweredReason.Refusal, unanswered.Reason);
        Assert.IsType<ChoiceDecisionAnswer>(exception.Response.Answers[0]);
        Assert.IsAssignableFrom<InvalidOperationException>(exception);
    }

    [Fact]
    public async Task GetDecisionAsync_MultipleUnansweredQuestionsAreAllNamed()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => new DecisionResponse(
            request.Questions.Select(static question => (DecisionAnswer)new UnansweredDecisionAnswer(question.Id, question.Kind)).ToList()));

        DecisionUnansweredException exception = await Assert.ThrowsAsync<DecisionUnansweredException>(
            () => client.GetDecisionAsync(RequestState, definition));

        Assert.Equal(["category", "refundRequestProbability", "satisfaction"], exception.QuestionIds);
    }

    [Fact]
    public void DecisionUnansweredException_ValidatesArguments()
    {
        Assert.Throws<ArgumentNullException>("response", () => new DecisionUnansweredException(null!, ["a"]));
        Assert.Throws<ArgumentNullException>("questionIds", () => new DecisionUnansweredException(new DecisionResponse(), null!));
    }

    [Theory]
    [InlineData("case")]
    [InlineData("extra")]
    [InlineData("wrong-kind")]
    [InlineData("wrong-id")]
    [InlineData("count")]
    [InlineData("unanswered-wrong-kind")]
    [InlineData("score-out-of-range")]
    public async Task GetDecisionAsync_RejectsResponseNotMatchingSentRequest(string mutation)
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using RecordingDecisionClient client = new(request => CreateMismatchedResponse(request, mutation));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetDecisionAsync(
            new TypedDecisionState("request"),
            definition));
        Assert.Equal(1, client.CallCount);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("reordered")]
    [InlineData("score-levels")]
    public async Task GetDecisionAsync_BindsPartialOrReorderedDistributions(string mutation)
    {
        using RecordingDecisionClient client = new(request => CreateMismatchedResponse(request, mutation));

        DecisionResponse<TypedDecisionResult> response = await client.GetDecisionAsync(
            new TypedDecisionState("request"),
            CreateTypedDefinition());

        Assert.Equal(TicketCategory.Technical, response.Result.Category);
        Assert.Equal(mutation == "score-levels" ? 1 : 1.6, response.Result.Satisfaction, precision: 12);
    }

    [Fact]
    public async Task GetDecisionAsync_PropagatesCancellation()
    {
        DecisionDefinition<TypedDecisionResult> definition = CreateTypedDefinition();
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request), cancel: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetDecisionAsync(
                new TypedDecisionState("cancelled"),
                definition,
                cancellationToken: cancellation.Token));
        Assert.Equal(1, client.CallCount);
    }

    [Fact]
    public async Task GetDecisionAsync_RejectsRequiredUnmappedProperties()
    {
        DecisionDefinition<RequiredUnmappedResult> definition = DecisionDefinition<RequiredUnmappedResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options);
        using RecordingDecisionClient client = new(request => new DecisionResponse([new BinaryDecisionAnswer(request.Questions[0].Id, 0.25)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetDecisionAsync(RequestState, definition));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetDecisionAsync_PreservesGlobalNumberHandlingAndIgnoreSettings(bool zero)
    {
        DecisionResponse<ConfiguredResult> response = await BindConfiguredResult(
            DecisionDefinition<ConfiguredResult>.Create(
                builder =>
                {
                    builder.BinaryProbability(result => result.Probability);
                    builder.Score(result => result.NativeScore, CreateLevels());
                    builder.ExpectedScore(result => result.ExpectedScore, CreateLevels());
                },
                DecisionConfiguredJsonContext.Default.Options),
            zero);

        Assert.Equal(zero ? 0 : 0.25, response.Result.Probability);
        Assert.Equal(zero ? 0 : 1.6, response.Result.NativeScore, precision: 12);
        Assert.Equal(zero ? 0 : 1.6, response.Result.ExpectedScore, precision: 12);
        Assert.Equal(3, response.Answers.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetDecisionAsync_PreservesPropertyNumberHandlingAndIgnoreSettings(bool zero)
    {
        DecisionResponse<PropertyConfiguredResult> response = await BindConfiguredResult(
            DecisionDefinition<PropertyConfiguredResult>.Create(
                builder =>
                {
                    builder.BinaryProbability(result => result.Probability);
                    builder.Score(result => result.NativeScore, CreateLevels());
                    builder.ExpectedScore(result => result.ExpectedScore, CreateLevels());
                },
                DecisionTestJsonContext.Default.Options),
            zero);

        Assert.Equal(zero ? 0 : 0.25, response.Result.Probability);
        Assert.Equal(zero ? 0 : 1.6, response.Result.NativeScore, precision: 12);
        Assert.Equal(zero ? 0 : 1.6, response.Result.ExpectedScore, precision: 12);
    }
}
