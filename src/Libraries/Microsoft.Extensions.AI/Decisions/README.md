# Experimental typed decision APIs

`Microsoft.Extensions.AI` builds on the `IDecisionClient` abstraction from `Microsoft.Extensions.AI.Abstractions` with typed APIs that declare decision questions from a .NET result type and bind provider answers back to it. See the [decision abstractions overview](../../Microsoft.Extensions.AI.Abstractions/Decisions/README.md) for questions, inputs, answers, and provider guidance.

## Typed definitions

A `DecisionDefinition<TResult>` declares one question per bound result property. Question IDs come from the JSON property names of `TResult`, and instructions default to the property's `[Description]` or name:

```csharp
#pragma warning disable MEAI001

using System.ComponentModel;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

DecisionDefinition<TicketDecision> definition = DecisionDefinition<TicketDecision>.Create(
    builder =>
    {
        builder.Choice(result => result.Category);
        builder.BinaryProbability(result => result.RefundProbability, "Is the customer asking for a refund?");
        builder.ExpectedScore(result => result.Urgency,
        [
            new("low", "Can wait for normal processing."),
            new("medium", "Should be handled today."),
            new("high", "Needs immediate attention."),
        ]);
    },
    TicketJsonContext.Default.Options);

public sealed record TicketDecision(
    [property: Description("Classify the customer's main concern.")] TicketCategory Category,
    double RefundProbability,
    double Urgency);

[JsonConverter(typeof(JsonStringEnumConverter<TicketCategory>))]
public enum TicketCategory
{
    [Description("Payment, invoice, or charge concerns.")] Billing,
    [Description("Product defects, errors, or outages.")] Technical,
    [Description("Sign-in, profile, or account access.")] Account,
}
```

| Builder method | Question | Bound value |
| --- | --- | --- |
| `Choice` | Choice over the enum's members, using their serialized names as candidate IDs and their `[Description]` or name as descriptions | The selected enum value |
| `BinaryProbability` | Binary | `BinaryDecisionAnswer.TrueProbability` |
| `Score` | Score over the supplied levels | `ScoreDecisionAnswer.Score`, which the provider must report |
| `ExpectedScore` | Score over the supplied levels | `ScoreDecisionAnswer.GetExpectedScore(question)` |

The definition uses the supplied `JsonSerializerOptions` to resolve the result contract, so it works with source-generated contexts and Native AOT.

## Getting a typed response

The typed `GetDecisionAsync` overloads send the definition's questions and bind the response to `TResult`. Binding throws `InvalidOperationException` when the answer for a declared question is missing or does not match its kind, candidates, or levels. The request-level inputs, shared by every question, are the state and optional `AIContent` items such as an image:

```csharp
DecisionResponse<TicketDecision> response = await client.GetDecisionAsync(ticket, definition);

DecisionResponse<TicketDecision> withImage = await client.GetDecisionAsync(
    ticketText,
    definition,
    contents: [new DataContent(screenshotBytes, "image/png")]);

TicketDecision decision = response.Result;
IReadOnlyDictionary<TicketCategory, double> categories = response.GetChoiceDistribution(result => result.Category);
string? modelId = response.ModelId;
```

State passed as a .NET object is serialized with the definition's `SerializerOptions`, so for Native AOT the state type must be in the same source-generated context as the result (for example, `TicketJsonContext.Default.Options`). For full control, serialize the state yourself with `JsonSerializer.SerializeToElement(state, typeInfo)` and pass the `JsonElement`. `AIContent` and sequences of `AIContent` can't be used as state; pass them through the `contents` parameter. The typed overloads always send state. To evaluate content without state, create a `DecisionRequest` from `definition.Questions`, set its `Contents`, call the untyped `IDecisionClient.GetDecisionAsync`, and read the answers as shown in [Reading untyped responses](#reading-untyped-responses).

`DecisionResponse<TResult>` derives from `DecisionResponse`, so the raw answers, `ModelId`, `Usage`, `RawRepresentation`, and `AdditionalProperties` are available alongside `Result`. The `GetChoiceDistribution` extension method maps a choice question's distribution to enum values.

## Unanswered questions

The typed APIs are all-or-nothing: when a provider returns an `UnansweredDecisionAnswer` for a question bound by the definition, they throw `DecisionUnansweredException` instead of producing a partially populated `TResult`. Its `QuestionIds` property lists the unanswered questions, and its `Response` property exposes the untyped response for diagnostics. Treat the exception as a signal to log, retry, or escalate:

```csharp
try
{
    DecisionResponse<TicketDecision> response = await client.GetDecisionAsync(ticket, definition);
    Route(response.Result);
}
catch (DecisionUnansweredException ex)
{
    logger.LogWarning("Decision left {QuestionIds} unanswered; escalating ticket {TicketId}.", ex.QuestionIds, ticket.Id);
    await EscalateToHumanAsync(ticket);
}
```

When partial answers are expected and useful, start with the untyped `IDecisionClient.GetDecisionAsync` instead, and read the answered questions as shown in the next section.

## Reading untyped responses

An untyped `DecisionResponse` returns each answer as a `DecisionAnswer`. Pattern match on the answer type to read the questions that were answered; an unanswered question is an `UnansweredDecisionAnswer` and doesn't match. A `DecisionEnumDefinition<TEnum>` maps candidate IDs to enum values:

```csharp
DecisionEnumDefinition<TicketCategory> categories = new(
[
    new(TicketCategory.Billing, "billing", "Payment, invoice, or charge concerns."),
    new(TicketCategory.Technical, "technical", "Product defects, errors, or outages."),
    new(TicketCategory.Account, "account", "Sign-in, profile, or account access."),
]);

DecisionResponse response = await client.GetDecisionAsync(
    ticket,
    TicketJsonContext.Default.Options,
    [categories.CreateQuestion("category", "Classify the customer's main concern."), refundQuestion]);

TicketCategory? category = response.GetAnswer("category") is ChoiceDecisionAnswer choice
    ? categories.Parse(choice.SelectedCandidateId)
    : null;

double? refundProbability = response.GetAnswer("refund") is BinaryDecisionAnswer refund
    ? refund.TrueProbability
    : null;
```

When every answer is required, use a `DecisionDefinition<TResult>` with the typed `GetDecisionAsync` overloads instead, which produce a complete `TResult` or throw `DecisionUnansweredException`.

## Exposing a definition as a tool

`AsAIFunction<TState>` exposes a definition as an `AIFunction` that accepts `TState` and returns `TResult`, so a chat model can request a decision through function calling:

```csharp
[JsonSerializable(typeof(SupportTicket))]
[JsonSerializable(typeof(TicketDecision))]
internal sealed partial class TicketJsonContext : JsonSerializerContext;

DecisionDefinition<TicketDecision> definition = DecisionDefinition<TicketDecision>.Create(
    builder => { /* declare questions */ },
    TicketJsonContext.Default.Options);

AIFunction evaluate = definition.AsAIFunction<SupportTicket>(decisionClient);
```

The function is named `EvaluateDecision` by default. When a chat request offers more than one decision function, give each a distinct `AIFunctionFactoryOptions.Name`, because function-invoking clients dispatch a call to the first function whose name matches:

```csharp
AIFunction triage = triageDefinition.AsAIFunction<SupportTicket>(decisionClient, new() { Name = "TriageTicket" });
AIFunction escalation = escalationDefinition.AsAIFunction<SupportTicket>(decisionClient, new() { Name = "AssessEscalation" });
```

The function serializes the state with the definition's `SerializerOptions`, the same as `GetDecisionAsync`, so those options must contain contracts for both the state and result types.

## Pipelines and dependency injection

Like the other `Microsoft.Extensions.AI` clients, a decision client can be wrapped in middleware with a `DecisionClientBuilder` and registered with dependency injection. `AddDecisionClient` and `AddKeyedDecisionClient` register the built pipeline as `IDecisionClient`, which is a singleton by default:

```csharp
builder.Services.AddDecisionClient(services => CreateProviderDecisionClient())
    .ConfigureOptions(options => options.ModelId ??= "decision-model")
    .UseLogging();
```

`ConfigureOptions` runs a callback on a clone of each call's `DecisionOptions`, or on new options when the caller passes none. `UseLogging` uses the registered `ILoggerFactory` unless you supply one. It logs invocations, completions, cancellations, and failures at `Debug` and `Error`. It logs the serialized request, options, and response only at `Trace`, because they contain the state and contents that are sent to the provider. Enable `Trace` only when that data is safe to log.

To build a pipeline without dependency injection, start from an existing client:

```csharp
IDecisionClient client = providerClient
    .AsBuilder()
    .UseLogging(loggerFactory)
    .Build();
```

The typed `GetDecisionAsync` overloads and `AsAIFunction` work with any `IDecisionClient`, including a built pipeline. To write custom middleware, derive from `DelegatingDecisionClient` and add it with `DecisionClientBuilder.Use`.

Like the typed `GetDecisionAsync` overloads, the function throws `DecisionUnansweredException` when a bound question is unanswered. To let the model see partial answers, expose the untyped call with `AIFunctionFactory.Create` and return what was answered together with the unanswered question IDs:

```csharp
AIFunction triage = AIFunctionFactory.Create(
    async (SupportTicket ticket, CancellationToken cancellationToken) =>
    {
        DecisionResponse response = await decisionClient.GetDecisionAsync(
            ticket,
            TicketJsonContext.Default.Options,
            [categories.CreateQuestion("category", "Classify the customer's main concern."), refundQuestion],
            cancellationToken: cancellationToken);

        return new PartialTicketTriage(
            RefundProbability: response.GetAnswer("refund") is BinaryDecisionAnswer refund ? refund.TrueProbability : null,
            Unanswered: [.. response.Answers.OfType<UnansweredDecisionAnswer>().Select(answer => answer.QuestionId)]);
    },
    new AIFunctionFactoryOptions { Name = "TriageTicket", SerializerOptions = TicketJsonContext.Default.Options });

public sealed record PartialTicketTriage(double? RefundProbability, string[] Unanswered);
```
