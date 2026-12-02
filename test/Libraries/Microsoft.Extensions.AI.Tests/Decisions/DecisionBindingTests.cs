// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using Xunit;
using static Microsoft.Extensions.AI.DecisionTypedTestData;

namespace Microsoft.Extensions.AI;

public class DecisionBindingTests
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

        Assert.Equal(Classification.Rejected, response.Bind(answers => answers.GetChoice("classification", definition)));
    }

    [Fact]
    public void Bind_MapsMixedAnswersToOwnedResult()
    {
        DecisionResponse response = CreateMixedResponse();

        DecisionResult result = response.Bind(answers =>
        {
            ScoreDecisionAnswer score = answers.GetScore("score");
            return new DecisionResult
            {
                Approved = answers.GetBinary("binary").TrueProbability > 0.5,
                Selected = answers.GetChoice("choice").SelectedCandidateId,
                Score = score.Score!.Value,
                ExpectedScore = score.GetExpectedScore(new ScoreDecisionQuestion("score", [new("low", "Low"), new("medium", "Medium"), new("high", "High")], "Score?"))!.Value,
            };
        });

        Assert.True(result.Approved);
        Assert.Equal("blue|candidate", result.Selected);
        Assert.Equal(1.6, result.Score);
        Assert.Equal(1.6, result.ExpectedScore, precision: 12);
    }

    [Fact]
    public void Bind_RejectsKindMismatchAndPropagatesMapperFailure()
    {
        DecisionResponse response = CreateMixedResponse();

        Assert.Throws<InvalidOperationException>(() => response.Bind(answers => answers.GetChoice("binary")));
        Assert.Throws<InvalidOperationException>(() => response.Bind(answers => answers.GetScore("choice")));
        Assert.Throws<InvalidOperationException>(() => response.Bind(answers => answers.GetBinary("score")));

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => response.Bind<DecisionResult>(_ => throw new InvalidOperationException("mapper failed")));
        Assert.Equal("mapper failed", exception.Message);

        Assert.Throws<ArgumentNullException>("response", () => ((DecisionResponse)null!).Bind(_ => 0));
        Assert.Throws<ArgumentNullException>("map", () => response.Bind<int>(null!));
    }

    [Fact]
    public void Bind_AllowsUnansweredQuestionsThatTheMappingDoesNotRead()
    {
        DecisionResponse response = CreateMixedResponse();
        response.Answers[2] = new UnansweredDecisionAnswer("score", DecisionKind.Score) { Reason = DecisionUnansweredReason.Refusal };

        string selected = response.Bind(answers => answers.GetChoice("choice").SelectedCandidateId);
        Assert.Equal("blue|candidate", selected);

        DecisionUnansweredException exception = Assert.Throws<DecisionUnansweredException>(
            () => response.Bind(answers => answers.GetScore("score")));
        Assert.Equal(["score"], exception.QuestionIds);
        Assert.Contains("'score'", exception.Message, StringComparison.Ordinal);
        Assert.Same(response, exception.Response);
    }
}
