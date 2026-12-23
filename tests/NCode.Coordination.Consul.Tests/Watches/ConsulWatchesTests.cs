// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Watches.Tests;

public sealed class ConsulWatchesTests : IDisposable
{
    private const string Path = "ncode-coordination/prod/ttcell/_r/ta/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?consistent";

    private const string PrefixReadRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?recurse&consistent";

    private const ulong FirstIndex = 7;

    private const ulong NextIndex = 9;

    private const long NothingSeen = 0;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static NullLogger<ConsulWatches> Logger { get; } = NullLogger<ConsulWatches>.Instance;

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    private ImmediateTimeProvider Pauses { get; } = new();

    public void Dispose() => Scope.Dispose();

    private ConsulStore CreateStore(ConsulScriptedHandler handler) =>
        ConsulScriptedServers.CreateStore(Scope, handler, Time);

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatches(null!, Pauses, Logger)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPauses_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatches(store, null!, Logger)
        );

        Assert.Equal("pauses", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatches(store, Pauses, null!)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    #endregion

    #region Store Property Tests

    [Fact]
    public void Store_Always_IsTheStoreGiven()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var watches = new ConsulWatches(store, Pauses, Logger);

        Assert.Same(store, watches.Store);
    }

    #endregion

    #region Pauses Property Tests

    [Fact]
    public void Pauses_Always_IsTheClockGiven()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var watches = new ConsulWatches(store, Pauses, Logger);

        Assert.Same(Pauses, watches.Pauses);
    }

    #endregion

    #region Logger Property Tests

    [Fact]
    public void Logger_Always_IsTheLoggerGiven()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var watches = new ConsulWatches(store, Pauses, Logger);

        Assert.Same(Logger, watches.Logger);
    }

    #endregion

    #region OpenKey Tests

    [Fact]
    public void OpenKey_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);

        var exception = Assert.Throws<ArgumentNullException>(() => watches.OpenKey(null!));

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public async Task OpenKey_Path_OpensACursorThatReadsTheKeyAlone()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var cursor = watches.OpenKey(Path);

        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    #endregion

    #region OpenPrefix Tests

    [Fact]
    public void OpenPrefix_NullPrefix_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);

        var exception = Assert.Throws<ArgumentNullException>(() => watches.OpenPrefix(null!));

        Assert.Equal("prefix", exception.ParamName);
    }

    [Fact]
    public async Task OpenPrefix_Prefix_OpensACursorThatReadsEveryKeyUnderIt()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var cursor = watches.OpenPrefix(Path);

        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(PrefixReadRoute, request.Target);
    }

    #endregion

    #region Join Tests

    [Fact]
    public void Join_NullOpened_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);

        var exception = Assert.Throws<ArgumentNullException>(() => watches.Join(target, null!));

        Assert.Equal("opened", exception.ParamName);
    }

    [Fact]
    public void Join_FirstWatch_OpensALoopOfItsFirstRead()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);
        var opened = new ConsulKvRead([], FirstIndex);

        var loop = watches.Join(target, opened);

        var (latest, _, _) = loop.Snapshot();
        Assert.Same(opened, latest);
        Assert.Equal(1, loop.Users);
    }

    [Fact]
    public void Join_SecondWatchOfTheKey_SharesTheLoop()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);
        var opened = new ConsulKvRead([], FirstIndex);
        var later = new ConsulKvRead([], NextIndex);
        var first = watches.Join(target, opened);

        var second = watches.Join(target, later);

        Assert.Same(first, second);
        Assert.Equal(2, second.Users);
    }

    [Fact]
    public void Join_SecondWatchOfTheKey_KeepsTheLoopsFirstAnswer()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);
        var opened = new ConsulKvRead([], FirstIndex);
        var later = new ConsulKvRead([], NextIndex);
        // Adds the first watch, which opens the loop that the second watch's join returns.
        _ = watches.Join(target, opened);

        var loop = watches.Join(target, later);

        var (latest, _, _) = loop.Snapshot();
        Assert.Same(opened, latest);
    }

    [Fact]
    public void Join_PrefixOfTheKeysPath_OpensALoopOfItsOwn()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var keyRead = new ConsulRead();
        var prefixRead = new ConsulRead { Recurse = true };
        var keyTarget = new ConsulWatchTarget(Path, keyRead);
        var prefixTarget = new ConsulWatchTarget(Path, prefixRead);
        var opened = new ConsulKvRead([], FirstIndex);
        var key = watches.Join(keyTarget, opened);

        var prefix = watches.Join(prefixTarget, opened);

        Assert.NotSame(key, prefix);
        Assert.Equal(1, prefix.Users);
    }

    #endregion

    #region Leave Tests

    [Fact]
    public void Leave_NullLoop_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);

        var exception = Assert.Throws<ArgumentNullException>(() => watches.Leave(null!));

        Assert.Equal("loop", exception.ParamName);
    }

    [Fact]
    public void Leave_OneOfTwoWatches_KeepsTheLoop()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);
        var opened = new ConsulKvRead([], FirstIndex);
        var loop = watches.Join(target, opened);
        // Adds a second watch to the loop, so the loop stays once the first watch leaves.
        _ = watches.Join(target, opened);

        watches.Leave(loop);

        var joined = watches.Join(target, opened);
        Assert.Same(loop, joined);
        Assert.Equal(2, joined.Users);
    }

    [Fact]
    public void Leave_LastWatch_LetsTheNextWatchOpenALoopOfItsOwn()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);
        var opened = new ConsulKvRead([], FirstIndex);
        var loop = watches.Join(target, opened);

        watches.Leave(loop);

        var joined = watches.Join(target, opened);
        Assert.NotSame(loop, joined);
        Assert.Equal(1, joined.Users);
    }

    [Fact]
    public async Task Leave_LastWatch_StopsTheLoopWithoutARead()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var watches = new ConsulWatches(store, Pauses, Logger);
        var read = new ConsulRead();
        var target = new ConsulWatchTarget(Path, read);
        var opened = new ConsulKvRead([], FirstIndex);
        var loop = watches.Join(target, opened);

        watches.Leave(loop);

        await Assert.ThrowsAsync<OperationCanceledException>(() => loop.Next(NothingSeen));
        Assert.Empty(handler.Requests);
    }

    #endregion
}
