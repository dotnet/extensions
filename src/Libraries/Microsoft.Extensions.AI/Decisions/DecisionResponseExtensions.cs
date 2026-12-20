// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Microsoft.Shared.DiagnosticIds;
using Microsoft.Shared.Diagnostics;

namespace Microsoft.Extensions.AI;

/// <summary>Provides extension methods for <see cref="DecisionResponse{TResult}"/>.</summary>
[Experimental(DiagnosticIds.Experiments.AIDecisions, UrlFormat = DiagnosticIds.UrlFormat)]
public static class DecisionResponseExtensions
{
    /// <summary>Gets the probability distribution of a choice-bound result property, keyed by enum value.</summary>
    /// <typeparam name="TResult">The application-owned result type.</typeparam>
    /// <typeparam name="TEnum">The enum type of the result property.</typeparam>
    /// <param name="response">The typed decision response.</param>
    /// <param name="selector">A direct result property selector.</param>
    /// <returns>The probability of each candidate in the answer's distribution.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> or <paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The selected property is not declared as a choice in the response's definition.</exception>
    public static IReadOnlyDictionary<TEnum, double> GetChoiceDistribution<TResult, TEnum>(
        this DecisionResponse<TResult> response,
        Expression<Func<TResult, TEnum>> selector)
        where TEnum : struct, Enum
    {
        _ = Throw.IfNull(response);
        _ = Throw.IfNull(selector);

        return response.Definition.GetChoiceDistribution(response, selector);
    }
}
