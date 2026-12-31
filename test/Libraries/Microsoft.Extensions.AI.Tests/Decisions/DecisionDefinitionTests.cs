// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using Xunit;
using static Microsoft.Extensions.AI.DecisionTypedTestData;

namespace Microsoft.Extensions.AI;

public class DecisionDefinitionTests
{
    [Fact]
    public void EnumDefinition_PreservesExactIdsAndRejectsInvalidMappings()
    {
        DecisionEnumDefinition<Classification> definition = new(
        [
            new(Classification.Approved, "approve|v1", "Approve the request"),
            new(Classification.Rejected, "reject|v1", "Reject the request"),
        ]);

        Assert.Equal(["approve|v1", "reject|v1"], definition.Candidates.Select(static c => c.Id));
        Assert.Equal(Classification.Approved, definition.Parse("approve|v1"));
        Assert.Throws<InvalidOperationException>(() => definition.Parse("approve"));
        Assert.Throws<ArgumentException>(() => new DecisionEnumDefinition<Classification>([]));
        Assert.Throws<ArgumentException>(() => new DecisionEnumDefinition<Classification>(
        [
            new(Classification.Approved, "one", "One"),
            new(Classification.Approved, "two", "Two"),
        ]));
        Assert.Throws<ArgumentException>(() => new DecisionEnumDefinition<Classification>(
        [
            new(Classification.Approved, "duplicate", "One"),
            new(Classification.Rejected, "duplicate", "Two"),
        ]));

        ChoiceDecisionQuestion question = definition.CreateQuestion("classification", "Classify the request.");
        Assert.Equal("classification", question.Id);
        Assert.Equal("Classify the request.", Assert.IsType<TextContent>(Assert.Single(question.Instructions)).Text);
        Assert.Equal(["approve|v1", "reject|v1"], question.Candidates.Select(static c => c.Id));

        DecisionResponse response = new(
        [
            new ChoiceDecisionAnswer("classification", "reject|v1", [new("approve|v1", 0.25), new("reject|v1", 0.75)]),
        ]);

        ChoiceDecisionAnswer answer = Assert.IsType<ChoiceDecisionAnswer>(response.GetAnswer("classification"));
        Assert.Equal(Classification.Rejected, definition.Parse(answer.SelectedCandidateId));
    }

    [Fact]
    public void Create_UsesExplicitDeclarationsAndMetadataDescriptions()
    {
        DecisionDefinition<TypedDecisionResult> definition = DecisionDefinition<TypedDecisionResult>.Create(
            builder =>
            {
                builder.Choice(result => result.Category);
                builder.BinaryProbability(result => result.RefundRequestProbability, "Explicit refund instruction.");
                builder.Score(result => result.Satisfaction, CreateLevels());
            },
            DecisionTestJsonContext.Default.Options);

        Assert.Equal(["category", "refundRequestProbability", "satisfaction"], definition.Questions.Select(static q => q.Id));
        Assert.Equal("Classify the customer's main concern.", GetInstructions(definition.Questions[0]));
        Assert.Equal("Explicit refund instruction.", GetInstructions(definition.Questions[1]));
        Assert.Equal("Rate the customer's satisfaction.", GetInstructions(definition.Questions[2]));
        Assert.Same(DecisionTestJsonContext.Default.TypedDecisionResult.Type, definition.ResultTypeInfo.Type);
        Assert.Same(definition.ResultTypeInfo.Options, definition.SerializerOptions);
        Assert.True(definition.SerializerOptions.IsReadOnly);

        ChoiceDecisionQuestion category = Assert.IsType<ChoiceDecisionQuestion>(definition.Questions[0]);
        Assert.Equal(["Billing", "Technical", "Account"], category.Candidates.Select(static candidate => candidate.Id));
        Assert.Equal(
            ["Payment, invoice, or charge concerns.", "Product defects, errors, outages, or troubleshooting.", "Sign-in, profile, or account-access concerns."],
            category.Candidates.Select(static candidate => Assert.IsType<TextContent>(Assert.Single(candidate.Description)).Text));
    }

    [Fact]
    public void Create_ValidatesArguments()
    {
        Assert.Throws<ArgumentNullException>("configure", () => DecisionDefinition<TypedDecisionResult>.Create(null!));
        Assert.Throws<ArgumentException>("configure", () => DecisionDefinition<TypedDecisionResult>.Create(
            _ => { },
            DecisionTestJsonContext.Default.Options));
        Assert.Throws<NotSupportedException>(() => DecisionDefinition<TypedDecisionResult>.Create(
            builder => builder.Choice(result => result.Category),
            DecisionResultOnlyJsonContext.Default.Options));
        Assert.Throws<ArgumentException>(() => DecisionDefinition<TypedDecisionResult>.Create(
            builder => builder.BinaryProbability(result => result.RefundRequestProbability, " "),
            DecisionTestJsonContext.Default.Options));
    }

    [Fact]
    public async Task ExpectedScore_UsesLevelIdsRegardlessOfReportedOrder()
    {
        DecisionDefinition<TypedDecisionResult> definition = DecisionDefinition<TypedDecisionResult>.Create(
            builder =>
            {
                builder.Choice(result => result.Category);
                builder.BinaryProbability(result => result.RefundRequestProbability);
                builder.ExpectedScore(result => result.Satisfaction, CreateLevels());
            },
            DecisionTestJsonContext.Default.Options);
        using RecordingDecisionClient client = new(request => CreateMismatchedResponse(request, "score-levels"));

        DecisionResponse<TypedDecisionResult> response = await client.GetDecisionAsync(new TypedDecisionState("request"), definition);

        Assert.Equal(1.6, response.Result.Satisfaction, precision: 12);
    }

    [Fact]
    public async Task ExpectedScore_UsesDistributionAndScoreRequiresReportedValue()
    {
        DecisionDefinition<TypedDecisionResult> expectedDefinition = DecisionDefinition<TypedDecisionResult>.Create(
            builder =>
            {
                builder.Choice(result => result.Category);
                builder.BinaryProbability(result => result.RefundRequestProbability);
                builder.ExpectedScore(result => result.Satisfaction, CreateLevels());
            },
            DecisionTestJsonContext.Default.Options);
        using RecordingDecisionClient client = new(request => CreateTypedDefinitionResponse(request, reportedScore: null));

        DecisionResponse<TypedDecisionResult> expectedResponse = await client.GetDecisionAsync(
            new TypedDecisionState("request"),
            expectedDefinition);

        Assert.Equal(1.6, expectedResponse.Result.Satisfaction, precision: 12);
        Assert.Null(((ScoreDecisionAnswer)expectedResponse.Answers[2]).Score);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetDecisionAsync(
            new TypedDecisionState("request"),
            CreateTypedDefinition()));
    }

    [Fact]
    public void Create_RejectsNestedDuplicateFlagsAndReadOnlySelectors()
    {
        Assert.Throws<ArgumentException>(() => DecisionDefinition<TypedDecisionResult>.Create(
            builder => builder.Choice(result => result.Nested.Category),
            DecisionTestJsonContext.Default.Options));

        Assert.Throws<ArgumentException>(() => DecisionDefinition<TypedDecisionResult>.Create(
            builder =>
            {
                builder.BinaryProbability(result => result.RefundRequestProbability);
                builder.Score(result => result.RefundRequestProbability, CreateLevels());
            },
            DecisionTestJsonContext.Default.Options));

        Assert.Throws<ArgumentException>(() => DecisionDefinition<FlagsResult>.Create(
            builder => builder.Choice(result => result.Value),
            DecisionTestJsonContext.Default.Options));

        Assert.Throws<ArgumentException>(() => DecisionDefinition<ReadOnlyResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options));
    }

    [Fact]
    public void Create_RejectsPropertiesIgnoredByTheJsonContract()
    {
        Assert.Throws<ArgumentException>("selector", () => DecisionDefinition<IgnoredConstructorResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options));

        Assert.Throws<ArgumentException>("selector", () => DecisionDefinition<IgnoredSettableResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options));
    }

    [Fact]
    public void Create_RejectsGetOnlyPropertyWhenSerializerUsesParameterlessConstructor()
    {
        Assert.Throws<ArgumentException>("selector", () => DecisionDefinition<AmbiguousConstructorResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.25)]
    public async Task Create_UsesJsonConstructorForGetOnlyProperties(double answer)
    {
        DecisionDefinition<AttributedConstructorResult> definition = DecisionDefinition<AttributedConstructorResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options);
        Assert.Equal("JSON constructor description.", GetInstructions(definition.Questions[0]));

        using RecordingDecisionClient client = new(request => new DecisionResponse([new BinaryDecisionAnswer(request.Questions[0].Id, answer)]));
        DecisionResponse<AttributedConstructorResult> response = await client.GetDecisionAsync(RequestState, definition);

        Assert.Equal(answer, response.Result.Probability);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.25)]
    public async Task Create_AcceptsInheritedGetOnlyPropertyBoundByDerivedConstructor(double answer)
    {
        DecisionDefinition<DerivedConstructorResult> definition = DecisionDefinition<DerivedConstructorResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options);
        Assert.Equal("Derived constructor description.", GetInstructions(definition.Questions[0]));

        using RecordingDecisionClient client = new(request => new DecisionResponse([new BinaryDecisionAnswer(request.Questions[0].Id, answer)]));
        DecisionResponse<DerivedConstructorResult> response = await client.GetDecisionAsync(RequestState, definition);

        Assert.Equal(answer, response.Result.Probability);
    }

    [Fact]
    public void Create_UsesPropertyDescriptionAndExplicitInstructionPrecedence()
    {
        DecisionDefinition<PropertyDescriptionResult> propertyDefinition = DecisionDefinition<PropertyDescriptionResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options);
        Assert.Equal("Description on the property.", GetInstructions(propertyDefinition.Questions[0]));

        DecisionDefinition<PropertyDescriptionResult> overrideDefinition = DecisionDefinition<PropertyDescriptionResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability, "Explicit instruction."),
            DecisionTestJsonContext.Default.Options);
        Assert.Equal("Explicit instruction.", GetInstructions(overrideDefinition.Questions[0]));
    }

    [Fact]
    public void Create_UsesConfiguredJsonPropertyName()
    {
        DecisionDefinition<JsonNamedResult> definition = DecisionDefinition<JsonNamedResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            DecisionTestJsonContext.Default.Options);

        Assert.Equal("refund_probability", definition.Questions[0].Id);
    }

    [Fact]
    public void Create_RejectsPropertySpecificEnumConverters()
    {
        Assert.Throws<NotSupportedException>(() => DecisionDefinition<PropertyConverterResult>.Create(
            builder => builder.Choice(result => result.Category),
            DecisionTestJsonContext.Default.Options));
    }

    [Fact]
    public async Task Create_UsesConfiguredEnumConverterForCandidateIds()
    {
        DecisionDefinition<CustomEnumResult> definition = DecisionDefinition<CustomEnumResult>.Create(
            builder => builder.Choice(result => result.Category),
            DecisionTestJsonContext.Default.Options);
        ChoiceDecisionQuestion question = Assert.IsType<ChoiceDecisionQuestion>(definition.Questions[0]);
        Assert.Equal(["billing-id", "technical-id", "account-id"], question.Candidates.Select(static candidate => candidate.Id));

        using RecordingDecisionClient client = new(request => new DecisionResponse(
        [
            new ChoiceDecisionAnswer(
                request.Questions[0].Id,
                "technical-id",
                [new("billing-id", 0.2), new("technical-id", 0.5), new("account-id", 0.3)]),
        ]));

        DecisionResponse<CustomEnumResult> response = await client.GetDecisionAsync(RequestState, definition);
        Assert.Equal(CustomCategory.Technical, response.Result.Category);
    }

    [Fact]
    public async Task Create_RejectsMaterializationWhenSerializationGetterMasksActualValue()
    {
        JsonSerializerOptions options = new()
        {
            TypeInfoResolver = DecisionTestJsonContext.Default.WithAddedModifier(typeInfo =>
            {
                if (typeInfo.Type == typeof(MaskedGetterResult))
                {
                    JsonPropertyInfo property = typeInfo.Properties.Single(static property => property.Name == nameof(MaskedGetterResult.Probability));
                    property.Set = static (obj, value) => ((MaskedGetterResult)obj).Probability = 0;
                    property.Get = static _ => 0.75;
                }
            }),
        };
        DecisionDefinition<MaskedGetterResult> definition = DecisionDefinition<MaskedGetterResult>.Create(
            builder => builder.BinaryProbability(result => result.Probability),
            options);
        using RecordingDecisionClient client = new(request => new DecisionResponse([new BinaryDecisionAnswer(request.Questions[0].Id, 0.75)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetDecisionAsync(RequestState, definition));
        Assert.False(options.IsReadOnly);
    }
}
