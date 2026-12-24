// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Benchmarks.Measurement;
using NCode.Coordination.Benchmarks.Workloads;

namespace NCode.Coordination.Benchmarks.Tests.Workloads;

public sealed class CounterWorkloadTests
{
    // The increments never wait in process, so a longer window would starve the tests that run beside these.
    private static TimeSpan Measured { get; } = TimeSpan.FromMilliseconds(50);

    private static LoadSettings Settings { get; } =
        new(CounterWorkload.SpreadHosts, TimeSpan.Zero, Measured);

    /// <summary>
    /// Runs the workload against the in-process provider and counts the hosts that registered it.
    /// </summary>
    /// <param name="isSpread">Whether the workload spreads its workers over hosts of its own.</param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>The number of hosts besides the run's own.</returns>
    private static async ValueTask<int> CountOtherHostsAsync(
        bool isSpread,
        CancellationToken cancellationToken
    )
    {
        var binding = new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName);
        var registrations = 0;
        var server = new BenchmarkServer(
            coordination =>
            {
                registrations++;
                coordination.AddInProcessProvider().Bind(binding);
            },
            null
        );
        var workload = new CounterWorkload(isSpread);

        using var host = BenchmarkHost.Create(server);
        await host.StartAsync(cancellationToken);
        try
        {
            await workload.RunAsync(host.Services, Settings, cancellationToken);
            return registrations - 1;
        }
        finally
        {
            await host.StopAsync(cancellationToken);
        }
    }

    #region Name Property Tests

    [Theory]
    [InlineData(false, BenchmarkWorkloadNames.Counter)]
    [InlineData(true, BenchmarkWorkloadNames.CounterHosts)]
    public void Name_Spread_IsTheNameOfTheWorkload(bool isSpread, string expected)
    {
        var workload = new CounterWorkload(isSpread);

        Assert.Equal(expected, workload.Name);
    }

    #endregion

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_NotSpread_BuildsNoOtherHost()
    {
        var token = TestContext.Current.CancellationToken;

        var otherHosts = await CountOtherHostsAsync(isSpread: false, token);

        Assert.Equal(0, otherHosts);
    }

    [Fact]
    public async Task RunAsync_Spread_BuildsAHostForEachOfItsProviders()
    {
        var token = TestContext.Current.CancellationToken;

        var otherHosts = await CountOtherHostsAsync(isSpread: true, token);

        Assert.Equal(CounterWorkload.SpreadHosts, otherHosts);
    }

    #endregion
}
