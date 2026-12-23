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
}
