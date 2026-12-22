// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulExpiringWriteTests
{
    private const string KeyspacePath = "p/prod/";

    private const string KeyPath = "p/prod/_o/ta/";

    private const ulong Deadline = 1_767_225_600_001UL;

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    #region At Tests

    [Fact]
    public void At_Deadline_IsTheKeyOfTheWriteAtThatDeadline()
    {
        var write = new ConsulExpiringWrite
        {
            KeyspacePath = KeyspacePath,
            Path = KeyPath,
            Value = [1],
            TimeToLive = TimeToLive,
        };

        var key = write.At(Deadline);

        var expected = new ConsulExpiringKey(KeyspacePath, KeyPath, Deadline);
        Assert.Equal(expected, key);
    }

    #endregion
}
