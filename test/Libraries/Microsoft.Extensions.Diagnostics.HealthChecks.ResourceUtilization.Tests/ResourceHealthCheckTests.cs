// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.ResourceMonitoring;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Microsoft.Extensions.Diagnostics.HealthChecks.Test;

public class ResourceHealthCheckTests
{
    [Theory]
    [ClassData(typeof(HealthCheckTestData))]
    public async Task TestCpuAndMemoryChecks(HealthStatus expected, double utilization, ulong memoryUsed, ulong totalMemory,
        ResourceUsageThresholds cpuThresholds, ResourceUsageThresholds memoryThresholds, string expectedDescription)
    {
        var systemResources = new SystemResources(1.0, 1.0, totalMemory, totalMemory);
        var dataTracker = new Mock<IResourceMonitor>();
        var samplingWindow = TimeSpan.FromSeconds(1);
        dataTracker
            .Setup(tracker => tracker.GetUtilization(samplingWindow))
            .Returns(new ResourceUtilization(cpuUsedPercentage: utilization, memoryUsedInBytes: memoryUsed, systemResources));

        var checkContext = new HealthCheckContext();
        var checkOptions = new ResourceUtilizationHealthCheckOptions
        {
            CpuThresholds = cpuThresholds,
            MemoryThresholds = memoryThresholds,
            SamplingWindow = samplingWindow
        };

        var options = Microsoft.Extensions.Options.Options.Create(checkOptions);
#if !NETFRAMEWORK
        using var healthCheck = new ResourceUtilizationHealthCheck(
            options,
            dataTracker.Object,
            Microsoft.Extensions.Options.Options.Create(new ResourceMonitoringOptions()));
#else
        using var healthCheck = new ResourceUtilizationHealthCheck(
            options,
            dataTracker.Object);
#endif
        var healthCheckResult = await healthCheck.CheckHealthAsync(checkContext);
        Assert.Equal(expected, healthCheckResult.Status);
        Assert.NotEmpty(healthCheckResult.Data);
        if (healthCheckResult.Status != HealthStatus.Healthy)
        {
            Assert.Equal(expectedDescription, healthCheckResult.Description);
        }
    }

    [Theory]
    [InlineData(HealthStatus.Healthy, 0, 0, 0, "")]
    [InlineData(HealthStatus.Healthy, 800, 0, 0, "")]
    [InlineData(HealthStatus.Degraded, 801, 0, 0, "Network connections usage is close to the limit")]
    [InlineData(HealthStatus.Degraded, 1000, 0, 0, "Network connections usage is close to the limit")]
    [InlineData(HealthStatus.Unhealthy, 1001, 0, 0, "Network connections usage is above the limit")]
    [InlineData(HealthStatus.Unhealthy, 1001, 95, 0, "CPU and network connections usage is above the limit")]
    [InlineData(HealthStatus.Degraded, 801, 0, 85, "Memory and network connections usage is close to the limit")]
    [InlineData(HealthStatus.Unhealthy, 1001, 95, 95, "CPU, memory and network connections usage is above the limit")]
    [InlineData(HealthStatus.Degraded, 801, 85, 85, "CPU, memory and network connections usage is close to the limit")]
    [InlineData(HealthStatus.Unhealthy, 1001, 85, 0, "Network connections usage is above the limit")]
    public async Task TestNetworkChecks(HealthStatus expected, long networkConnectionsCount, double cpuUsedPercentage, double memoryUsedPercentage, string expectedDescription)
    {
        var options = new ResourceUtilizationHealthCheckOptions
        {
            CpuThresholds = new ResourceUsageThresholds { DegradedUtilizationPercentage = 80, UnhealthyUtilizationPercentage = 90 },
            MemoryThresholds = new ResourceUsageThresholds { DegradedUtilizationPercentage = 80, UnhealthyUtilizationPercentage = 90 },
            NetworkThresholds = new NetworkUsageThresholds { DegradedConnectionsCount = 800, UnhealthyConnectionsCount = 1000 }
        };

        var healthCheckResult = await ResourceUtilizationHealthCheck.EvaluateHealthStatusAsync(cpuUsedPercentage, memoryUsedPercentage, networkConnectionsCount, options);

        Assert.Equal(expected, healthCheckResult.Status);
        Assert.Equal(networkConnectionsCount, healthCheckResult.Data["NetworkConnectionsCount"]);
        if (healthCheckResult.Status != HealthStatus.Healthy)
        {
            Assert.Equal(expectedDescription, healthCheckResult.Description);
        }
    }

    [Fact]
    public async Task TestNetworkChecks_DefaultThresholdsAreNotReported()
    {
        var options = new ResourceUtilizationHealthCheckOptions();

        var healthCheckResult = await ResourceUtilizationHealthCheck.EvaluateHealthStatusAsync(0, 0, 100_000, options);

        Assert.Equal(HealthStatus.Healthy, healthCheckResult.Status);
        Assert.Equal(100_000L, healthCheckResult.Data["NetworkConnectionsCount"]);
    }

#if !NETFRAMEWORK
    [Fact]
    public async Task TestNetworkChecks_WithObservableInstruments()
    {
        var checkOptions = Microsoft.Extensions.Options.Options.Create(new ResourceUtilizationHealthCheckOptions
        {
            UseObservableResourceMonitoringInstruments = true,
            NetworkThresholds = new NetworkUsageThresholds { DegradedConnectionsCount = 100, UnhealthyConnectionsCount = 200 }
        });

        using var healthCheck = new ResourceUtilizationHealthCheck(
            checkOptions,
            Mock.Of<IResourceMonitor>(),
            Microsoft.Extensions.Options.Options.Create(new ResourceMonitoringOptions()));

        using var meter = new System.Diagnostics.Metrics.Meter("Microsoft.Extensions.Diagnostics.ResourceMonitoring");
        _ = meter.CreateObservableUpDownCounter<long>(
            "system.network.connections",
            () => new[]
            {
                new System.Diagnostics.Metrics.Measurement<long>(120, new System.Diagnostics.TagList { new("system.network.state", "established") }),
                new System.Diagnostics.Metrics.Measurement<long>(60, new System.Diagnostics.TagList { new("system.network.state", "listen") })
            },
            unit: "{connection}",
            description: "Number of network connections by state.");

        var healthCheckResult = await healthCheck.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, healthCheckResult.Status);
        Assert.Equal("Network connections usage is close to the limit", healthCheckResult.Description);
        Assert.Equal(180L, healthCheckResult.Data["NetworkConnectionsCount"]);

        // A second check re-records the instruments and must not accumulate the previous total.
        var secondResult = await healthCheck.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(180L, secondResult.Data["NetworkConnectionsCount"]);
    }
#endif

#if !NETFRAMEWORK
    [Fact]
    public void TestNullChecks()
    {
        Assert.Throws<ArgumentException>(() => new ResourceUtilizationHealthCheck(
            Mock.Of<IOptions<ResourceUtilizationHealthCheckOptions>>(),
            null!,
            Mock.Of<IOptions<ResourceMonitoringOptions>>()));
    }
#else
    [Fact]
    public void TestNullChecks()
    {
        Assert.Throws<ArgumentException>(() => new ResourceUtilizationHealthCheck(
            Mock.Of<IOptions<ResourceUtilizationHealthCheckOptions>>(),
            null!));
    }
#endif
}
