// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.DataAnnotations;

namespace Microsoft.Extensions.Diagnostics.HealthChecks;

/// <summary>
/// Threshold settings for the network usage checked by <see cref="ResourceUtilizationHealthCheckOptions"/>.
/// </summary>
/// <remarks>
/// Network usage is measured as the total number of TCP connections reported by the
/// <c>system.network.connections</c> instrument of the Resource Monitoring library
/// (summed across all connection states and IP versions). Unlike CPU and memory, there is no
/// container quota to express network usage as a percentage, so the thresholds are absolute
/// connection counts configured by the user.
/// </remarks>
public class NetworkUsageThresholds
{
    /// <summary>
    /// Gets or sets the TCP connections count threshold for the degraded state.
    /// </summary>
    /// <value>
    /// The default value is <see langword="null" />, meaning the degraded state is not reported for network usage.
    /// </value>
    [Range(0.0, long.MaxValue)]
    public long? DegradedConnectionsCount { get; set; }

    /// <summary>
    /// Gets or sets the TCP connections count threshold for the unhealthy state.
    /// </summary>
    /// <value>
    /// The default value is <see langword="null" />, meaning the unhealthy state is not reported for network usage.
    /// </value>
    [Range(0.0, long.MaxValue)]
    public long? UnhealthyConnectionsCount { get; set; }
}
