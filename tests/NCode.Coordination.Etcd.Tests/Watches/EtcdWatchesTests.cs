// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchesTests(EtcdServers servers) : IDisposable
{
    private static byte[] Key { get; } = "k/"u8.ToArray();

    private static EtcdWatchRange Range { get; } = new(Key, null);

    private static ValueTask<long?> ReadNothingAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<long?>(null);

    private EtcdServiceSetup<EtcdWatches> Setup { get; } =
        new(servers, (server, _, _) => EtcdTestScope.CreateWatches(server));

    private EtcdTestScope Scope { get; } = new();

    public void Dispose()
    {
        Scope.Dispose();
        Setup.Dispose();
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatches(null!, TimeProvider.System, NullLogger<EtcdWatches>.Instance)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTime_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatches(server, null!, NullLogger<EtcdWatches>.Instance)
        );

        Assert.Equal("time", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLogger_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdWatches(server, TimeProvider.System, null!)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    #endregion

    #region WatchAsync Tests

    [Fact]
    public void WatchAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            watches.WatchAsync(null!, 1, TestContext.Current.CancellationToken)
        );

        Assert.Equal("range", exception.ParamName);
    }

    [Fact]
    public void WatchAsync_StartBelowOne_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            watches.WatchAsync(Range, 0, TestContext.Current.CancellationToken)
        );

        Assert.Equal("start", exception.ParamName);
    }

    [Fact]
    public async Task WatchAsync_ACompactedRevision_EndsAfterResync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var server = EtcdScriptedServers.Create(
            Scope,
            "{\"result\":{\"created\":true}}\n{\"result\":{\"canceled\":true,\"compact_revision\":\"3\"}}\n"
        );
        var watches = EtcdTestScope.CreateWatches(server);
        var batches = new List<EtcdWatchBatch>();

        await foreach (var batch in watches.WatchAsync(Range, 1, cancellationToken))
        {
            batches.Add(batch);
        }

        var only = Assert.Single(batches);
        Assert.True(only.IsResync);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task WatchAsync_FromAPastRevision_ReplaysEachChangeOfTheRange(string release)
    {
        var (server, watches) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = EtcdTestScope.NewKey("watches");
        byte[] first = [.. prefix, (byte)'a'];
        byte[] second = [.. prefix, (byte)'b'];
        var end = EtcdKeys.RangeEnd(prefix);
        var putFirst = new EtcdPutRequest { Key = first, Value = [1] };
        var putSecond = new EtcdPutRequest { Key = second, Value = [2] };
        var deleteFirst = new EtcdDeleteRangeRequest { Key = first };
        var written = await server.PutAsync(putFirst, cancellationToken);
        await server.PutAsync(putSecond, cancellationToken);
        await server.DeleteRangeAsync(deleteFirst, cancellationToken);
        var start = written.Header?.Revision ?? 0;
        var range = new EtcdWatchRange(prefix, end);

        var changes = new List<EtcdWatchEvent>();
        await using var stream = watches
            .WatchAsync(range, start, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        while (changes.Count < 3 && await stream.MoveNextAsync())
        {
            changes.AddRange(stream.Current.Events);
        }

        Assert.Collection(
            changes,
            change => Assert.Equal(first, change.Kv?.Key),
            change => Assert.Equal(second, change.Kv?.Key),
            change =>
            {
                Assert.True(change.IsDelete);
                Assert.Equal(first, change.PrevKv?.Key);
            }
        );
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.ReadAsync(null!, false, TestContext.Current.CancellationToken)
        );

        Assert.Equal("range", exception.ParamName);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    public async Task ReadAsync_CountOnly_ReadsTheCountAndTheRevision(string release)
    {
        var (server, watches) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = EtcdTestScope.NewKey("watches");
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var written = await server.PutAsync(put, cancellationToken);
        var range = new EtcdWatchRange(key, null);

        var counted = await watches.ReadAsync(range, true, cancellationToken);
        var read = await watches.ReadAsync(range, false, cancellationToken);

        Assert.Equal(1L, counted.Count);
        Assert.Empty(counted.Kvs);
        Assert.True(counted.Header?.Revision >= written.Header?.Revision);
        var held = Assert.Single(read.Kvs);
        Assert.Equal([1], held.Value);
    }

    #endregion

    #region ReadPresentRevisionAsync Tests

    [Fact]
    public async Task ReadPresentRevisionAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.ReadPresentRevisionAsync(null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("range", exception.ParamName);
    }

    [Fact]
    public async Task ReadPresentRevisionAsync_ARangeWithNoKey_ReadsNull()
    {
        var server = EtcdScriptedServers.Create(Scope, """{"header":{"revision":"5"}}""");
        var watches = EtcdTestScope.CreateWatches(server);

        var revision = await watches.ReadPresentRevisionAsync(
            Range,
            TestContext.Current.CancellationToken
        );

        Assert.Null(revision);
    }

    [Fact]
    public async Task ReadPresentRevisionAsync_ARangeWithAKey_ReadsTheRevisionOfTheRead()
    {
        var server = EtcdScriptedServers.Create(
            Scope,
            """{"header":{"revision":"5"},"count":"1"}"""
        );
        var watches = EtcdTestScope.CreateWatches(server);

        var revision = await watches.ReadPresentRevisionAsync(
            Range,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(5L, revision);
    }

    [Fact]
    public async Task ReadPresentRevisionAsync_AKeyWithNoRevision_IsUnavailableAndKnown()
    {
        var server = EtcdScriptedServers.Create(Scope, """{"count":"1"}""");
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await watches.ReadPresentRevisionAsync(Range, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.NoRevisionMessage, exception.Message);
    }

    #endregion

    #region WaitForDeletionAsync Tests

    [Fact]
    public async Task WaitForDeletionAsync_NullRange_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.WaitForDeletionAsync(
                null!,
                ReadNothingAsync,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal("range", exception.ParamName);
    }

    [Fact]
    public async Task WaitForDeletionAsync_NullRead_Throws()
    {
        var (_, watches) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await watches.WaitForDeletionAsync(Range, null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("read", exception.ParamName);
    }

    [Fact]
    public async Task WaitForDeletionAsync_NothingToWaitFor_SendsNoRequest()
    {
        var handler = new EtcdScriptedHandler();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);

        await watches.WaitForDeletionAsync(
            Range,
            ReadNothingAsync,
            TestContext.Current.CancellationToken
        );

        Assert.Empty(handler.Uris);
    }

    [Fact]
    public async Task WaitForDeletionAsync_AWriteThenACompaction_ReadsAgainAndWaitsForTheDeletion()
    {
        var first =
            """{"result":{"header":{"revision":"4"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"5"},"events":[{"kv":{"key":"ay8=","value":"AQ==","mod_revision":"5"}}]}}"""
            + "\n"
            + """{"result":{"header":{"revision":"6"},"canceled":true,"compact_revision":"6"}}"""
            + "\n";
        var second =
            """{"result":{"header":{"revision":"6"},"created":true}}"""
            + "\n"
            + """{"result":{"header":{"revision":"7"},"events":[{"type":"DELETE","kv":{"key":"ay8=","mod_revision":"7"}}]}}"""
            + "\n";
        var handler = new EtcdScriptedHandler(first, second);
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken cancellationToken)
        {
            reads++;
            return ValueTask.FromResult<long?>(reads == 1 ? 4 : 6);
        }

        await watches.WaitForDeletionAsync(
            Range,
            ReadHeldAsync,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(2, reads);
        Assert.Collection(
            handler.Uris,
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath),
            uri => Assert.Equal("/v3/watch", uri?.AbsolutePath)
        );
        Assert.Collection(
            handler.Bodies,
            body => Assert.Contains("\"start_revision\":\"5\"", body, StringComparison.Ordinal),
            body => Assert.Contains("\"start_revision\":\"7\"", body, StringComparison.Ordinal)
        );
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task WaitForDeletionAsync_AKeyDeletedAfterTheRead_CompletesAtTheDeletion(
        string release
    )
    {
        var (server, watches) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = EtcdTestScope.NewKey("watches");
        var range = new EtcdWatchRange(key, null);
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var delete = new EtcdDeleteRangeRequest { Key = key };
        await server.PutAsync(put, cancellationToken);
        var held = await watches.ReadPresentRevisionAsync(range, cancellationToken);
        await server.DeleteRangeAsync(delete, cancellationToken);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken token)
        {
            reads++;
            return ValueTask.FromResult(held);
        }

        await watches.WaitForDeletionAsync(range, ReadHeldAsync, cancellationToken);

        Assert.NotNull(held);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task WaitForDeletionAsync_AWatchEtcdEndsTwiceInARow_ThrowsWithoutReadingAgain()
    {
        const string canceled =
            "{\"result\":{\"header\":{},\"created\":true,\"canceled\":true,\"cancel_reason\":\"permission denied\"}}\n";
        var handler = new EtcdScriptedHandler(canceled, canceled);
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken cancellationToken)
        {
            reads++;
            return ValueTask.FromResult<long?>(4);
        }

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await watches.WaitForDeletionAsync(
                Range,
                ReadHeldAsync,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Equal(EtcdWatchCursor.CanceledMessage, exception.Message);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task WaitForDeletionAsync_ACanceledToken_ThrowsBeforeTheWatch()
    {
        var handler = new EtcdScriptedHandler();
        var server = EtcdScriptedServers.Create(Scope, handler);
        var watches = EtcdTestScope.CreateWatches(server);
        var canceled = new CancellationToken(canceled: true);
        var reads = 0;

        ValueTask<long?> ReadHeldAsync(CancellationToken cancellationToken)
        {
            reads++;
            return ValueTask.FromResult<long?>(4);
        }

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await watches.WaitForDeletionAsync(Range, ReadHeldAsync, canceled)
        );

        Assert.Equal(1, reads);
        Assert.Empty(handler.Uris);
    }

    #endregion
}
