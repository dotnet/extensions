# The Microsoft.Extensions.AI.Evaluation libraries

`Microsoft.Extensions.AI.Evaluation` is a set of .NET libraries defined in the following NuGet packages that have been designed to work together to support building processes for evaluating the quality of AI software.

* [`Microsoft.Extensions.AI.Evaluation`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation) - Defines core abstractions and types for supporting evaluation.
* [`Microsoft.Extensions.AI.Evaluation.Quality`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.Quality) - Contains evaluators that can be used to evaluate the quality of AI responses in your projects including Relevance, Truth, Completeness, Fluency, Coherence, Retrieval, Equivalence and Groundedness.
* [`Microsoft.Extensions.AI.Evaluation.Safety`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.Safety) - Contains a set of evaluators that are built atop the Azure AI Foundry Evaluation service that can be used to evaluate the content safety of AI responses in your projects including Protected Material, Groundedness Pro, Ungrounded Attributes, Hate and Unfairness, Self Harm, Violence, Sexual, Code Vulnerability and Indirect Attack.
* [`Microsoft.Extensions.AI.Evaluation.NLP`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.NLP) - Contains a set of evaluators that implement common algorithms for evaluating machine translation and natural
language processing tasks. Evaluators currently include BLEU, GLEU and F1 scores.
* [`Microsoft.Extensions.AI.Evaluation.Reporting`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.Reporting) - Contains support for caching LLM responses, storing the results of evaluations and generating reports from that data.
* [`Microsoft.Extensions.AI.Evaluation.Reporting.Azure`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.Reporting.Azure) - Supports the `Microsoft.Extensions.AI.Evaluation.Reporting` library with an implementation for caching LLM responses and storing the evaluation results in an Azure Storage container.
* [`Microsoft.Extensions.AI.Evaluation.Console`](https://www.nuget.org/packages/Microsoft.Extensions.AI.Evaluation.Console) - A command line dotnet tool for generating reports and managing evaluation data.

## Install the packages

From the command-line:

```console
dotnet add package Microsoft.Extensions.AI.Evaluation
dotnet add package Microsoft.Extensions.AI.Evaluation.Quality
dotnet add package Microsoft.Extensions.AI.Evaluation.Safety
dotnet add package Microsoft.Extensions.AI.Evaluation.Reporting
dotnet add package Microsoft.Extensions.AI.Evaluation.NLP
```

Or directly in the C# project file:

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.Extensions.AI.Evaluation" Version="[CURRENTVERSION]" />
  <PackageReference Include="Microsoft.Extensions.AI.Evaluation.Quality" Version="[CURRENTVERSION]" />
  <PackageReference Include="Microsoft.Extensions.AI.Evaluation.Safety" Version="[CURRENTVERSION]" />
  <PackageReference Include="Microsoft.Extensions.AI.Evaluation.Reporting" Version="[CURRENTVERSION]" />
  <PackageReference Include="Microsoft.Extensions.AI.Evaluation.NLP" Version="[CURRENTVERSION]" />
</ItemGroup>
```

You can optionally add the `Microsoft.Extensions.AI.Evaluation.Reporting.Azure` package in either of these places if you need Azure Storage support.

## Install the command line tool

```console
dotnet tool install Microsoft.Extensions.AI.Evaluation.Console --create-manifest-if-needed
```

## Usage examples

For `Microsoft.Extensions.AI.Evaluation` library usage examples, see the following tutorials:

* [Quickstart: Evaluate response quality](https://learn.microsoft.com/dotnet/ai/evaluation/evaluate-ai-response)
* [Tutorial: Evaluate response quality with caching and reporting](https://learn.microsoft.com/dotnet/ai/evaluation/evaluate-with-reporting)
* [Tutorial: Evaluate response safety with caching and reporting](https://learn.microsoft.com/dotnet/ai/evaluation/evaluate-safety)

## Using a reasoning model as the judge

The quality evaluators in `Microsoft.Extensions.AI.Evaluation.Quality` send fixed `ChatOptions` to the judge chat client
(for example, temperature 0, top-p 1, presence and frequency penalties 0, and a maximum output token limit; the exact
options vary by evaluator, see the remarks on each evaluator). Reasoning models (for example, the GPT-5 family and the
o-series) do not support the sampling parameters (`temperature`, `top_p`, `presence_penalty`, and
`frequency_penalty`), so requests from an evaluator to such a model are rejected unless those parameters are cleared.

To use a reasoning model as the judge, wrap it with `ConfigureOptions` so the unsupported parameters are cleared
before the request reaches the model:

```csharp
IChatClient judge = reasoningModelClient
    .AsBuilder()
    .ConfigureOptions(options =>
    {
        options.Temperature = null;
        options.TopP = null;
        options.PresencePenalty = null;
        options.FrequencyPenalty = null;
        options.MaxOutputTokens = null; // Reasoning tokens count against the output limit.
    })
    .Build();

var chatConfiguration = new ChatConfiguration(judge);
```

Note that without `temperature` set to 0, scores are less deterministic, and the evaluation prompts were tuned for
GPT-4o.

## Feedback & Contributing

We welcome feedback and contributions in [our GitHub repo](https://github.com/dotnet/extensions).

## Supported Platforms

This package includes .NET Framework compatible targets, but is not officially supported on .NET Framework.
