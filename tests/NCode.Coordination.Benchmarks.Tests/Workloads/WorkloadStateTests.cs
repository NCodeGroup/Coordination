// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Benchmarks.Measurement;
using NCode.Coordination.Benchmarks.Workloads;

namespace NCode.Coordination.Benchmarks.Tests.Workloads;

public sealed class WorkloadStateTests
{
    #region CreateTimeToLive Tests

    [Fact]
    public void CreateTimeToLive_WhenSettingsAreTheDefaults_OutlastsEveryWorkloadAndItsWait()
    {
        var warmup = TimeSpan.FromSeconds(2);
        var duration = TimeSpan.FromSeconds(10);
        var settings = new LoadSettings(32, warmup, duration);
        var workloads = BenchmarkWorkloads.All.Length;
        var run = (warmup + duration + WorkloadState.DeliveryLimit) * workloads;

        var timeToLive = WorkloadState.CreateTimeToLive(settings);

        Assert.True(timeToLive.Duration > run);
    }

    #endregion
}
