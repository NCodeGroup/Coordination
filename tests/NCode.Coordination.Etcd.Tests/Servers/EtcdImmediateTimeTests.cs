// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdImmediateTimeTests
{
    #region CreateTimer Tests

    [Fact]
    public async Task CreateTimer_ADelayOfAnHour_FiresAtOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new EtcdImmediateTime();
        var delay = TimeSpan.FromHours(1);
        var bound = TimeSpan.FromSeconds(10);

        var waited = Task.Delay(delay, time, cancellationToken);
        await waited.WaitAsync(bound, cancellationToken);

        Assert.True(waited.IsCompletedSuccessfully);
    }

    #endregion
}
