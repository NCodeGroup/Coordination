// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchShareTests : IDisposable
{
    private const string ShareKey = "a2V5";

    private static byte[] Key { get; } = "k/"u8.ToArray();

    private static EtcdWatchRange Range { get; } = new(Key, null);

    private static void Ignore(EtcdWatchShare share) { }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdWatchCursor CreateCursor(long start)
    {
        var server = EtcdScriptedServers.Create(Scope);

        return new EtcdWatchCursor(
            server,
            TimeProvider.System,
            NullLogger<EtcdWatches>.Instance,
            Range,
            start
        );
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullCursor_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchShare(null!, ShareKey, Ignore)
        );

        Assert.Equal("cursor", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKey_Throws()
    {
        var cursor = CreateCursor(5);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchShare(cursor, null!, Ignore)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullEnded_Throws()
    {
        var cursor = CreateCursor(5);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatchShare(cursor, ShareKey, null!)
        );

        Assert.Equal("ended", exception.ParamName);
    }

    #endregion

    #region TryJoin Tests

    [Fact]
    public void TryJoin_ARevisionBeforeTheStreams_JoinsNothing()
    {
        var cursor = CreateCursor(5);
        var share = new EtcdWatchShare(cursor, ShareKey, Ignore);

        var subscriber = share.TryJoin(4);

        Assert.Null(subscriber);
    }

    [Fact]
    public void TryJoin_AfterTheLastWatchLeft_JoinsNothing()
    {
        var cursor = CreateCursor(5);
        var ended = 0;
        var share = new EtcdWatchShare(cursor, ShareKey, _ => ended++);
        var first = share.TryJoin(5);
        Assert.NotNull(first);

        share.Leave(first);
        var second = share.TryJoin(5);

        Assert.Null(second);
        Assert.Equal(1, ended);
    }

    #endregion

    #region Leave Tests

    [Fact]
    public void Leave_NullSubscriber_Throws()
    {
        var cursor = CreateCursor(5);
        var share = new EtcdWatchShare(cursor, ShareKey, Ignore);

        var exception = Assert.Throws<ArgumentNullException>(() => share.Leave(null!));

        Assert.Equal("subscriber", exception.ParamName);
    }

    [Fact]
    public void Leave_OneOfTwoWatches_KeepsTheShare()
    {
        var cursor = CreateCursor(5);
        var ended = 0;
        var share = new EtcdWatchShare(cursor, ShareKey, _ => ended++);
        var first = share.TryJoin(5);
        var second = share.TryJoin(6);
        Assert.NotNull(first);
        Assert.NotNull(second);

        share.Leave(first);
        var third = share.TryJoin(5);

        Assert.NotNull(third);
        Assert.Equal(0, ended);
    }

    #endregion
}
