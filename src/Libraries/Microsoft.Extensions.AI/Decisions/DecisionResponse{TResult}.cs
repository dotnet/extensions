// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Microsoft.Shared.DiagnosticIds;

namespace Microsoft.Extensions.AI;

/// <summary>Represents a decision response together with the typed result bound from its answers.</summary>
/// <typeparam name="TResult">The application-owned result type.</typeparam>
[Experimental(DiagnosticIds.Experiments.AIDecisions, UrlFormat = DiagnosticIds.UrlFormat)]
public sealed class DecisionResponse<TResult> : DecisionResponse
{
    internal DecisionResponse(TResult result, DecisionResponse response, DecisionDefinition<TResult> definition)
        : base(response.Answers)
    {
        Result = result;
        Definition = definition;
        ModelId = response.ModelId;
        Usage = response.Usage;
        RawRepresentation = response.RawRepresentation;
        AdditionalProperties = response.AdditionalProperties;
    }

    /// <summary>Gets the bound result.</summary>
    public TResult Result { get; }

    internal DecisionDefinition<TResult> Definition { get; }
}
