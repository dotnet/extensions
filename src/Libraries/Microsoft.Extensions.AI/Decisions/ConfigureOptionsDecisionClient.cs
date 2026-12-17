// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Shared.DiagnosticIds;
using Microsoft.Shared.Diagnostics;

namespace Microsoft.Extensions.AI;

/// <summary>Represents a delegating decision client that configures a <see cref="DecisionOptions"/> instance used by the remainder of the pipeline.</summary>
[Experimental(DiagnosticIds.Experiments.AIDecisions, UrlFormat = DiagnosticIds.UrlFormat)]
public sealed class ConfigureOptionsDecisionClient : DelegatingDecisionClient
{
    /// <summary>The callback delegate used to configure options.</summary>
    private readonly Action<DecisionOptions> _configureOptions;

    /// <summary>Initializes a new instance of the <see cref="ConfigureOptionsDecisionClient"/> class with the specified <paramref name="configure"/> callback.</summary>
    /// <param name="innerClient">The inner client.</param>
    /// <param name="configure">
    /// The delegate to invoke to configure the <see cref="DecisionOptions"/> instance. It is passed a clone of the caller-supplied <see cref="DecisionOptions"/> instance
    /// (or a newly constructed instance if the caller-supplied instance is <see langword="null"/>).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="innerClient"/> or <paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The <paramref name="configure"/> delegate is passed either a new instance of <see cref="DecisionOptions"/> if
    /// the caller didn't supply a <see cref="DecisionOptions"/> instance, or a clone (via <see cref="DecisionOptions.Clone"/>) of the caller-supplied
    /// instance if one was supplied.
    /// </remarks>
    public ConfigureOptionsDecisionClient(IDecisionClient innerClient, Action<DecisionOptions> configure)
        : base(innerClient)
    {
        _configureOptions = Throw.IfNull(configure);
    }

    /// <inheritdoc/>
    public override async Task<DecisionResponse> GetDecisionAsync(
        DecisionRequest request, DecisionOptions? options = null, CancellationToken cancellationToken = default)
    {
        return await base.GetDecisionAsync(request, Configure(options), cancellationToken);
    }

    /// <summary>Creates and configures the <see cref="DecisionOptions"/> to pass along to the inner client.</summary>
    private DecisionOptions Configure(DecisionOptions? options)
    {
        options = options?.Clone() ?? new();

        _configureOptions(options);

        return options;
    }
}
