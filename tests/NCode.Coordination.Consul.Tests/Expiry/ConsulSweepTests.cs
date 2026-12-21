// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulSweepTests(ConsulServers servers) : IDisposable
{
    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Short { get; } = TimeSpan.FromSeconds(2);

    private static TimeSpan Long { get; } = TimeSpan.FromSeconds(60);

    private static TimeSpan BeforeBucket { get; } = TimeSpan.FromSeconds(1);

    private static TimeSpan AfterBucket { get; } = TimeSpan.FromSeconds(11);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private sealed record Setup(
        ConsulServer Server,
        ConsulKeys Keys,
        ConsulExpiryIndex Index,
        FakeTimeProvider Time,
        ConsulSweep Sweep,
        string KeyspacePath,
        string KeyPath
    );

    private Setup CreateSetup(string release)
    {
        var single = servers.Single(release);
        var id = Guid.NewGuid().ToString("N");
        var prefix = $"{KeyPrefix}sweep-{id}/";
        var settings = new ConsulSettings(single.Address, prefix) { Token = ConsulCluster.Token };
        var transport = ConsulTransport.Create();
        Scope.Own(transport);
        var server = new ConsulServer(transport, settings);
        var keys = new ConsulKeys(prefix);
        var index = new ConsulExpiryIndex(keys);
        var time = new FakeTimeProvider(Start);
        var sweep = new ConsulSweep(server, keys, time, NullLogger<ConsulSweep>.Instance);
        var keyspace = new Keyspace("prod");
        var keyspacePath = keys.ForKeyspace(keyspace);
        var key = keyspace.CreateKey("a");
        var keyPath = keys.ForKey(key, ConsulKeys.Records);

        return new Setup(server, keys, index, time, sweep, keyspacePath, keyPath);
    }

    private static ulong DeadlineAfter(Setup setup, TimeSpan duration)
    {
        var now = ConsulDeadline.Now(setup.Time);
        var timeToLive = new TimeToLive(duration);

        return ConsulDeadline.From(now, timeToLive);
    }

    private static async ValueTask WriteAsync(Setup setup, ulong deadline)
    {
        var key = new ConsulTxnKv
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = setup.KeyPath,
            Value = [1],
            Flags = deadline,
        };
        var operations = new List<ConsulTxnKv> { key };
        setup.Index.AddEntries(operations, setup.KeyspacePath, setup.KeyPath, deadline);

        var outcome = await setup.Server.TransactAsync(
            operations,
            TestContext.Current.CancellationToken
        );

        Assert.True(outcome.Applied);
        setup.Index.MarkRegistered(setup.KeyspacePath);
    }

    private static async ValueTask<int> CountAsync(Setup setup, string path, bool recurse)
    {
        var read = new ConsulRead { Recurse = recurse, Consistent = true };
        var found = await setup.Server.ReadAsync(path, read, TestContext.Current.CancellationToken);

        return found.Entries.Length;
    }

    private static string EntryPathOf(Setup setup, ulong deadline)
    {
        var bucket = ConsulDeadline.BucketOf(deadline);

        return ConsulKeys.ForExpiryEntry(setup.KeyspacePath, bucket, setup.KeyPath);
    }

    #region SweepAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_BeforeTheDeadline_KeepsTheKeyAndItsEntry(string release)
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline);
        setup.Time.Advance(BeforeBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entryPath = EntryPathOf(setup, deadline);
        var keys = await CountAsync(setup, setup.KeyPath, recurse: false);
        var entries = await CountAsync(setup, entryPath, recurse: false);
        Assert.Equal(1, keys);
        Assert.Equal(1, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_PastTheDeadlineAndItsBucket_DeletesTheKeyAndItsBucket(
        string release
    )
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var bucket = ConsulDeadline.BucketOf(deadline);
        var bucketPath = ConsulKeys.ForExpiryBucket(setup.KeyspacePath, bucket);
        var keys = await CountAsync(setup, setup.KeyPath, recurse: false);
        var entries = await CountAsync(setup, bucketPath, recurse: true);
        Assert.Equal(0, keys);
        Assert.Equal(0, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_KeyDeletedBeforeItsDeadline_DeletesOnlyItsEntry(string release)
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline);
        var neighbor = setup.KeyPath + "neighbor/";
        byte[] value = [2];
        await setup.Server.PutAsync(neighbor, value, TestContext.Current.CancellationToken);
        await setup.Server.DeleteAsync(setup.KeyPath, TestContext.Current.CancellationToken);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entryPath = EntryPathOf(setup, deadline);
        var entries = await CountAsync(setup, entryPath, recurse: false);
        var neighbors = await CountAsync(setup, neighbor, recurse: false);
        Assert.Equal(0, entries);
        Assert.Equal(1, neighbors);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_KeyPutAgainWithoutADeadline_KeepsTheKeyAndDeletesItsEntry(
        string release
    )
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline);
        byte[] value = [3];
        await setup.Server.PutAsync(setup.KeyPath, value, TestContext.Current.CancellationToken);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entryPath = EntryPathOf(setup, deadline);
        var keys = await CountAsync(setup, setup.KeyPath, recurse: false);
        var entries = await CountAsync(setup, entryPath, recurse: false);
        Assert.Equal(1, keys);
        Assert.Equal(0, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_KeyRewrittenWithALaterDeadline_KeepsItsNewEntry(string release)
    {
        var setup = CreateSetup(release);
        var first = DeadlineAfter(setup, Short);
        await WriteAsync(setup, first);
        var second = DeadlineAfter(setup, Long);
        await WriteAsync(setup, second);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var firstPath = EntryPathOf(setup, first);
        var secondPath = EntryPathOf(setup, second);
        var keys = await CountAsync(setup, setup.KeyPath, recurse: false);
        var firstEntries = await CountAsync(setup, firstPath, recurse: false);
        var secondEntries = await CountAsync(setup, secondPath, recurse: false);
        Assert.Equal(1, keys);
        Assert.Equal(0, firstEntries);
        Assert.Equal(1, secondEntries);
    }

    #endregion
}
