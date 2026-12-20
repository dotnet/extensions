// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Extensions.AI;

public static class SingletonDecisionClientExtensions
{
    public static DecisionClientBuilder UseSingletonMiddleware(this DecisionClientBuilder builder)
        => builder.Use((inner, services)
            => new DecisionClientDependencyInjectionPatterns.SingletonMiddleware(inner, services));
}
