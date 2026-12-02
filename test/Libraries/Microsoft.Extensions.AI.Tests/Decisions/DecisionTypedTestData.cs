// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable SA1402 // Test models and their source-generated contexts are co-located.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.Extensions.AI;

internal static class DecisionTypedTestData
{
    internal static JsonElement RequestState => JsonSerializer.SerializeToElement("request", DecisionTestJsonContext.Default.String);

    internal static string GetInstructions(DecisionQuestion question) =>
        Assert.IsType<TextContent>(Assert.Single(question.Instructions)).Text;

    internal static DecisionScoreLevel[] CreateLevels() =>
    [
        new("low", "Low"),
        new("medium", "Medium"),
        new("high", "High"),
    ];

    internal static async Task<DecisionResponse<TResult>> BindConfiguredResult<TResult>(DecisionDefinition<TResult> definition, bool zero)
    {
        using RecordingDecisionClient client = new(request => CreateConfiguredSerializationResponse(request, zero));
        DecisionResponse<TResult> response = await client.GetDecisionAsync(RequestState, definition);
        Assert.Equal(1, client.CallCount);
        return response;
    }

    internal static DecisionResponse CreateConfiguredSerializationResponse(DecisionRequest request, bool zero)
    {
        double[] distribution = zero ? [1, 0, 0] : [0.1, 0.2, 0.7];
        return new DecisionResponse(
        [
            new BinaryDecisionAnswer(request.Questions[0].Id, zero ? 0 : 0.25),
            new ScoreDecisionAnswer(request.Questions[1].Id, zero ? 0 : 1.6, CreateDistribution((ScoreDecisionQuestion)request.Questions[1], distribution)),
            new ScoreDecisionAnswer(request.Questions[2].Id, null, CreateDistribution((ScoreDecisionQuestion)request.Questions[2], distribution)),
        ]);
    }

    internal static DecisionProbability[] CreateDistribution(ScoreDecisionQuestion question, double[] values) =>
        values.Select((value, index) => new DecisionProbability(question.Levels[index].Id, value)).ToArray();

    internal static DecisionDefinition<TypedDecisionResult> CreateTypedDefinition() =>
        DecisionDefinition<TypedDecisionResult>.Create(
            builder =>
            {
                builder.Choice(result => result.Category);
                builder.BinaryProbability(result => result.RefundRequestProbability);
                builder.Score(result => result.Satisfaction, CreateLevels());
            },
            DecisionTestJsonContext.Default.Options);

    internal static DecisionResponse CreateTypedDefinitionResponse(DecisionRequest request, double? reportedScore = 1.6)
    {
        ChoiceDecisionQuestion choice = (ChoiceDecisionQuestion)request.Questions[0];
        return new DecisionResponse(
        [
            new ChoiceDecisionAnswer(
                choice.Id,
                choice.Candidates[1].Id,
                [new(choice.Candidates[0].Id, 0.2), new(choice.Candidates[1].Id, 0.5), new(choice.Candidates[2].Id, 0.3)]),
            new BinaryDecisionAnswer(request.Questions[1].Id, 0.25),
            new ScoreDecisionAnswer(request.Questions[2].Id, reportedScore, CreateDistribution((ScoreDecisionQuestion)request.Questions[2], [0.1, 0.2, 0.7])),
        ])
        {
            ModelId = "test-model",
        };
    }

    internal static DecisionResponse CreateMismatchedResponse(DecisionRequest request, string mutation)
    {
        DecisionResponse response = CreateTypedDefinitionResponse(request);
        ChoiceDecisionQuestion choice = (ChoiceDecisionQuestion)request.Questions[0];
        switch (mutation)
        {
            case "case":
                response.Answers[0] = new ChoiceDecisionAnswer(choice.Id, "technical", [new("Billing", 0.2), new("technical", 0.5), new("Account", 0.3)]);
                break;
            case "missing":
                response.Answers[0] = new ChoiceDecisionAnswer(choice.Id, "Technical", [new("Billing", 0.5), new("Technical", 0.5)]);
                break;
            case "reordered":
                response.Answers[0] = new ChoiceDecisionAnswer(choice.Id, "Technical", [new("Technical", 0.5), new("Billing", 0.2), new("Account", 0.3)]);
                break;
            case "extra":
                response.Answers[0] = new ChoiceDecisionAnswer(
                    choice.Id,
                    "Technical",
                    [new("Billing", 0.2), new("Technical", 0.5), new("Account", 0.2), new("Other", 0.1)]);
                break;
            case "wrong-kind":
                response.Answers[0] = new BinaryDecisionAnswer(choice.Id, 0.5);
                break;
            case "wrong-id":
                response.Answers[1] = new BinaryDecisionAnswer("different-question", 0.25);
                break;
            case "count":
                response.Answers.RemoveAt(2);
                break;
            case "unanswered-wrong-kind":
                response.Answers[1] = new UnansweredDecisionAnswer(request.Questions[1].Id, DecisionKind.Score);
                break;
            case "score-out-of-range":
                response.Answers[2] = new ScoreDecisionAnswer(request.Questions[2].Id, 3, CreateDistribution((ScoreDecisionQuestion)request.Questions[2], [0.1, 0.2, 0.7]));
                break;
            case "score-levels":
                ScoreDecisionQuestion score = (ScoreDecisionQuestion)request.Questions[2];
                response.Answers[2] = new ScoreDecisionAnswer(score.Id, 1, [new(score.Levels[2].Id, 0.7), new(score.Levels[1].Id, 0.2), new(score.Levels[0].Id, 0.1)]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        return response;
    }

    internal static DecisionResponse CreateMixedResponse() =>
        new(
        [
            new BinaryDecisionAnswer("binary", 0.75),
            new ChoiceDecisionAnswer("choice", "blue|candidate", [new("red|candidate", 0.2), new("blue|candidate", 0.5), new("green|candidate", 0.3)]),
            new ScoreDecisionAnswer("score", 1.6, [new("low", 0.1), new("medium", 0.2), new("high", 0.7)]),
        ]);

    internal enum Classification
    {
        Approved,
        Rejected,
    }

    internal enum TicketCategory
    {
        [Description("Payment, invoice, or charge concerns.")]
        Billing,

        [Description("Product defects, errors, outages, or troubleshooting.")]
        Technical,

        [Description("Sign-in, profile, or account-access concerns.")]
        Account,
    }

    [Flags]
    internal enum FlagCategory
    {
        None = 0,
        First = 1,
        Second = 2,
    }

    [JsonConverter(typeof(CustomCategoryConverter))]
    internal enum CustomCategory
    {
        Billing,
        Technical,
        Account,
    }

    internal sealed record TypedDecisionResult(
        [Description("Classify the customer's main concern.")] TicketCategory Category,
        [Description("Is the customer requesting a refund or payment reversal?")] double RefundRequestProbability,
        [Description("Rate the customer's satisfaction.")] double Satisfaction)
    {
        public NestedResult Nested { get; } = new();
    }

    internal sealed record NestedResult
    {
        public TicketCategory Category { get; init; }
    }

    internal sealed record TypedDecisionState(string Message);

    internal sealed record UnregisteredState(string Value);

    internal sealed record PropertyDescriptionResult
    {
        [Description("Description on the property.")]
        public double Probability { get; init; }
    }

    internal sealed record JsonNamedResult
    {
        [JsonPropertyName("refund_probability")]
        public double Probability { get; init; }
    }

    internal sealed class ReadOnlyResult
    {
        public double Probability { get; }
    }

    internal sealed class IgnoredConstructorResult
    {
        public IgnoredConstructorResult(double probability)
        {
            Probability = probability;
        }

        [JsonIgnore]
        public double Probability { get; }

        public double Other { get; set; }
    }

    internal sealed class IgnoredSettableResult
    {
        [JsonIgnore]
        public double Probability { get; set; }

        public double Other { get; set; }
    }

    internal sealed class AmbiguousConstructorResult
    {
        public AmbiguousConstructorResult()
        {
        }

        public AmbiguousConstructorResult(double probability)
        {
            Probability = probability;
        }

        public double Probability { get; }
    }

    internal sealed class AttributedConstructorResult
    {
        public AttributedConstructorResult([Description("Unused constructor description.")] double probability, string label)
        {
            Probability = probability;
            Label = label;
        }

        [JsonConstructor]
        public AttributedConstructorResult([Description("JSON constructor description.")] double probability)
        {
            Probability = probability;
            Label = string.Empty;
        }

        public double Probability { get; }

        public string Label { get; }
    }

    internal class ConstructorResultBase
    {
        protected ConstructorResultBase(double probability)
        {
            Probability = probability;
        }

        public double Probability { get; }
    }

    internal sealed class DerivedConstructorResult : ConstructorResultBase
    {
        public DerivedConstructorResult([Description("Derived constructor description.")] double probability)
            : base(probability)
        {
        }
    }

    internal sealed class RequiredUnmappedResult
    {
        public double Probability { get; set; }

        [JsonRequired]
        public string Required { get; set; } = null!;
    }

    internal sealed record CustomEnumResult(CustomCategory Category);

    internal sealed record PropertyConverterResult(
        [property: JsonConverter(typeof(CustomCategoryConverter))] CustomCategory Category);

    internal sealed record FlagsResult(FlagCategory Value);

    internal sealed class MaskedGetterResult
    {
        public double Probability { get; set; }
    }

    internal sealed class DecisionResult
    {
        public bool Approved { get; set; }
        public string? Selected { get; set; }
        public double Score { get; set; }
        public double ExpectedScore { get; set; }
    }

    internal sealed class ConfiguredResult
    {
        public double Probability { get; set; }
        public double NativeScore { get; set; }
        public double ExpectedScore { get; set; }
    }

    internal sealed class PropertyConfiguredResult
    {
        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Probability { get; set; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double NativeScore { get; set; }

        [JsonNumberHandling(JsonNumberHandling.WriteAsString)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double ExpectedScore { get; set; }
    }

    internal sealed class CustomCategoryConverter : JsonConverter<CustomCategory>
    {
        public override CustomCategory Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetString() switch
            {
                "billing-id" => CustomCategory.Billing,
                "technical-id" => CustomCategory.Technical,
                "account-id" => CustomCategory.Account,
                _ => throw new JsonException(),
            };

        public override void Write(Utf8JsonWriter writer, CustomCategory value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value switch
            {
                CustomCategory.Billing => "billing-id",
                CustomCategory.Technical => "technical-id",
                CustomCategory.Account => "account-id",
                _ => throw new JsonException(),
            });
    }

    internal sealed class RecordingDecisionClient(Func<DecisionRequest, DecisionResponse> responseFactory, bool cancel = false) : IDecisionClient
    {
        public int CallCount { get; private set; }

        public DecisionOptions? Options { get; private set; }

        public DecisionRequest? LastRequest { get; private set; }

        public Task<DecisionResponse> GetDecisionAsync(
            DecisionRequest request,
            DecisionOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            Options = options;
            LastRequest = request;
            if (cancel)
            {
                return Task.FromCanceled<DecisionResponse>(cancellationToken);
            }

            return Task.FromResult(responseFactory(request));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(DecisionTypedTestData.TypedDecisionResult))]
[JsonSerializable(typeof(DecisionTypedTestData.TypedDecisionState))]
[JsonSerializable(typeof(DecisionTypedTestData.TicketCategory))]
[JsonSerializable(typeof(DecisionTypedTestData.Classification))]
[JsonSerializable(typeof(DecisionTypedTestData.FlagCategory))]
[JsonSerializable(typeof(DecisionTypedTestData.CustomCategory))]
[JsonSerializable(typeof(DecisionTypedTestData.FlagsResult))]
[JsonSerializable(typeof(DecisionTypedTestData.PropertyDescriptionResult))]
[JsonSerializable(typeof(DecisionTypedTestData.JsonNamedResult))]
[JsonSerializable(typeof(DecisionTypedTestData.ReadOnlyResult))]
[JsonSerializable(typeof(DecisionTypedTestData.IgnoredConstructorResult))]
[JsonSerializable(typeof(DecisionTypedTestData.IgnoredSettableResult))]
[JsonSerializable(typeof(DecisionTypedTestData.AmbiguousConstructorResult))]
[JsonSerializable(typeof(DecisionTypedTestData.AttributedConstructorResult))]
[JsonSerializable(typeof(DecisionTypedTestData.DerivedConstructorResult))]
[JsonSerializable(typeof(DecisionTypedTestData.RequiredUnmappedResult))]
[JsonSerializable(typeof(DecisionTypedTestData.CustomEnumResult))]
[JsonSerializable(typeof(DecisionTypedTestData.PropertyConverterResult))]
[JsonSerializable(typeof(DecisionTypedTestData.MaskedGetterResult))]
[JsonSerializable(typeof(DecisionTypedTestData.PropertyConfiguredResult))]
[JsonSerializable(typeof(JsonElement?))]
internal sealed partial class DecisionTestJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    NumberHandling = JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(DecisionTypedTestData.ConfiguredResult))]
internal sealed partial class DecisionConfiguredJsonContext : JsonSerializerContext;
