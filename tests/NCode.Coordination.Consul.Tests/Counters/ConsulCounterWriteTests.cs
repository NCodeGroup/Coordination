// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Counters.Tests;

public sealed class ConsulCounterWriteTests
{
    private const string CounterPath = "p/prod/_c/tc/";

    private static Keyspace Keyspace { get; } = new("prod");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("c");

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    #region Constructor Tests

    [Fact]
    public void Constructor_NullKey_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulCounterWrite(null!, CounterPath, TimeToLive)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPath_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulCounterWrite(Key, null!, TimeToLive)
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTimeToLive_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulCounterWrite(Key, CounterPath, null!)
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion
}
