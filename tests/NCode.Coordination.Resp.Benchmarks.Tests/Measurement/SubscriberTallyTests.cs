// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Tests.Measurement;

public sealed class SubscriberTallyTests
{
    #region WaitForDeliveriesAsync Tests

    [Fact]
    public async Task WaitForDeliveriesAsync_AllDelivered_ReturnsAtOnce()
    {
        var tally = new SubscriberTally();
        tally.CountSent();
        tally.CountSent();
        tally.CountDelivery();
        tally.CountDelivery();

        var canceled = new CancellationToken(canceled: true);
        var quiet = TimeSpan.FromSeconds(2);
        var timeout = TimeSpan.FromSeconds(10);

        await tally.WaitForDeliveriesAsync(quiet, timeout, canceled);
    }

    [Fact]
    public async Task WaitForDeliveriesAsync_DeliveriesStop_ReturnsAfterTheQuietPeriod()
    {
        var tally = new SubscriberTally();
        tally.CountSent();
        tally.CountSent();
        tally.CountDelivery();

        var quiet = TimeSpan.FromMilliseconds(100);
        var timeout = TimeSpan.FromSeconds(10);
        var limit = TimeSpan.FromSeconds(5);
        var started = Stopwatch.GetTimestamp();

        await tally.WaitForDeliveriesAsync(quiet, timeout, TestContext.Current.CancellationToken);

        var elapsed = Stopwatch.GetElapsedTime(started);
        Assert.True(elapsed >= quiet);
        Assert.True(elapsed < limit);
    }

    #endregion
}
