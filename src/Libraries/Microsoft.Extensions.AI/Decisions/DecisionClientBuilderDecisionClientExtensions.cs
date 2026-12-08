// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Shared.DiagnosticIds;
using Microsoft.Shared.Diagnostics;

namespace Microsoft.Extensions.AI;

/// <summary>Provides extension methods for working with <see cref="IDecisionClient"/> in the context of <see cref="DecisionClientBuilder"/>.</summary>
[Experimental(DiagnosticIds.Experiments.AIDecisions, UrlFormat = DiagnosticIds.UrlFormat)]
public static class DecisionClientBuilderDecisionClientExtensions
{
    /// <summary>Creates a new <see cref="DecisionClientBuilder"/> using <paramref name="innerClient"/> as its inner client.</summary>
    /// <param name="innerClient">The client to use as the inner client.</param>
    /// <returns>The new <see cref="DecisionClientBuilder"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="innerClient"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// This method is equivalent to using the <see cref="DecisionClientBuilder"/> constructor directly,
    /// specifying <paramref name="innerClient"/> as the inner client.
    /// </remarks>
    public static DecisionClientBuilder AsBuilder(this IDecisionClient innerClient)
    {
        _ = Throw.IfNull(innerClient);

        return new DecisionClientBuilder(innerClient);
    }
}
