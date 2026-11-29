// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.InProcess.Tests;

public sealed class InProcessRecordTableTests
{
    #region Enter Tests

    [Fact]
    public void Enter_WhenADueDeadlineThrows_ReleasesTheLockAndRethrows()
    {
        var time = InProcessTesting.CreateTime();
        using var table = new InProcessRecordTable(time);
        var oneSecond = TimeSpan.FromSeconds(1);
        var timeToLive = new TimeToLive(oneSecond);
        var expiry = InProcessExpiry.Begin(time, timeToLive);
        var twoSeconds = TimeSpan.FromSeconds(2);
        time.Advance(twoSeconds);
        using (table.Gate.EnterScope())
        {
            _ = table.Deadlines.Add(expiry, () =>
                throw new InvalidOperationException("The deadline failed.")
            );
        }

        var exception = Assert.Throws<InvalidOperationException>(() =>
        {
            using var scope = table.Enter();
        });

        Assert.Equal("The deadline failed.", exception.Message);
        Assert.False(table.Gate.IsHeldByCurrentThread);
    }

    #endregion
}
