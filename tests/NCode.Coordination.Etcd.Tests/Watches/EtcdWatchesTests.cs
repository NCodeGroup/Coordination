// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchesTests(EtcdServers servers) : IDisposable
{
    private static byte[] Key { get; } = "k/"u8.ToArray();

    private static EtcdWatchRange Range { get; } = new(Key, null);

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
    public async Task WatchAsync_ACompactedRevision_EndsAfterCompacted()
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
        Assert.True(only.IsCompacted);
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
}
