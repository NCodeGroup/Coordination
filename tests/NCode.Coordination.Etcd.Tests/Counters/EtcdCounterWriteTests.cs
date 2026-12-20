// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Counters.Tests;

public sealed class EtcdCounterWriteTests
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    #region Constructor Tests

    [Fact]
    public void Constructor_NullKey_Throws()
    {
        byte[] name = [1];

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterWrite(null!, name, TimeToLive)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullName_Throws()
    {
        var key = Keyspace.CreateKey("a");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterWrite(key, null!, TimeToLive)
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTimeToLive_Throws()
    {
        var key = Keyspace.CreateKey("a");
        byte[] name = [1];

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdCounterWrite(key, name, null!)
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region Seconds Property Tests

    [Fact]
    public void Seconds_TimeToLive_IsTheWholeSecondsOfItsLease()
    {
        var key = Keyspace.CreateKey("a");
        byte[] name = [1];

        var write = new EtcdCounterWrite(key, name, TimeToLive);

        Assert.Equal(60, write.Seconds);
    }

    #endregion
}
