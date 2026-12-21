// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdSteppedTimeTests
{
    #region StepAsync Tests

    [Fact]
    public async Task StepAsync_ADelayOnTheClock_CompletesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        var delay = TimeSpan.FromHours(1);
        var waited = Task.Delay(delay, time, cancellationToken);

        await time.StepAsync(delay, cancellationToken);

        Assert.True(waited.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task StepAsync_BeforeADelay_WaitsForIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdSteppedTime();
        var delay = TimeSpan.FromHours(1);
        var stepped = time.StepAsync(delay, cancellationToken).AsTask();
        var pending = stepped.IsCompleted;

        var waited = Task.Delay(delay, time, cancellationToken);
        await stepped;

        Assert.False(pending);
        Assert.True(waited.IsCompletedSuccessfully);
    }

    #endregion
}
