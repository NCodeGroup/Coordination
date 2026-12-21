// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulServerRequestTests(ConsulServers servers) : IDisposable
{
    private static Uri ClosedAddress { get; } = new("http://127.0.0.1:1/");

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulTxnKv[] CheckNotExistsAndSet(string key)
    {
        var check = new ConsulTxnKv { Verb = ConsulTxnKv.Verbs.CheckNotExists, Key = key };
        var set = new ConsulTxnKv
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = key,
            Value = [1],
        };
        return [check, set];
    }

    private static async ValueTask<string> CreateLiveSessionAsync(
        ConsulServer server,
        CancellationToken cancellationToken
    )
    {
        var create = new ConsulSessionCreateRequest
        {
            Ttl = "10s",
            Behavior = "delete",
            LockDelay = "0s",
            NodeChecks = [],
        };
        return await server.CreateSessionAsync(create, cancellationToken);
    }

    private ConsulServer CreateServer(
        Uri address,
        string? token,
        string? datacenter = null,
        TimeSpan? blockingWait = null
    )
    {
        var settings = new ConsulSettings(address, KeyPrefix)
        {
            Token = token,
            Datacenter = datacenter,
            BlockingWait = blockingWait ?? ConsulSettings.DefaultBlockingWait,
        };
        var transport = ConsulTransport.Create();
        var server = new ConsulServer(transport, settings);
        Scope.Own(transport);

        return server;
    }

    #region PutAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task PutAsync_NewKey_StoresItsValue(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var key = NewKey("seam");
        byte[] value = [1, 2];
        var read = new ConsulRead { Consistent = true };

        var put = await server.PutAsync(key, value, TestContext.Current.CancellationToken);
        var stored = await server.ReadAsync(key, read, TestContext.Current.CancellationToken);

        Assert.True(put);
        var entry = Assert.Single(stored.Entries);
        Assert.Equal(key, entry.Key);
        Assert.Equal(value, entry.Value);
        Assert.Equal(entry.ModifyIndex, entry.CreateIndex);
        Assert.True(stored.Index >= entry.ModifyIndex);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task PutAsync_OutsideThePermittedPrefix_IsAccessDeniedAndKnown(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var id = Guid.NewGuid().ToString("N");
        var key = $"outside/{id}/";
        byte[] value = [1];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(key, value, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region DeleteAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task DeleteAsync_StoredKey_DeletesIt(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var key = NewKey("seam");
        byte[] value = [1, 2];
        var read = new ConsulRead { Consistent = true };
        await server.PutAsync(key, value, TestContext.Current.CancellationToken);

        var deleted = await server.DeleteAsync(key, TestContext.Current.CancellationToken);
        var after = await server.ReadAsync(key, read, TestContext.Current.CancellationToken);

        Assert.True(deleted);
        Assert.Empty(after.Entries);
    }

    #endregion

    #region ReadAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_WithoutAToken_IsAccessDeniedAndKnown(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, null);
        var key = NewKey("seam");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync(key, default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_WithADatacenterThatDoesNotExist_IsUnavailableAndKnown(
        string release
    )
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token, "nowhere");
        var key = NewKey("seam");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync(key, default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_BlockingOnAnAbsentKey_EndsWhenAnotherTaskPutsIt(string release)
    {
        var single = servers.Single(release);
        var wait = TimeSpan.FromSeconds(30);
        var server = CreateServer(single.Address, ConsulCluster.Token, null, wait);
        var key = NewKey("seam");
        byte[] value = [1, 2];
        var absent = await server.ReadAsync(key, default, TestContext.Current.CancellationToken);
        var blocking = new ConsulRead { WaitIndex = absent.Index };
        var limit = TimeSpan.FromSeconds(10);

        var pending = server.ReadAsync(key, blocking, TestContext.Current.CancellationToken);
        // The put may reach Consul before or after the blocking read does,
        // and the read ends with the new index either way.
        await server.PutAsync(key, value, TestContext.Current.CancellationToken);
        var answer = await pending.AsTask().WaitAsync(limit, TestContext.Current.CancellationToken);
        // A write to another key may end the read first, with a greater index and no entry: read again from that index.
        while (answer.Entries.IsEmpty)
        {
            var again = new ConsulRead { WaitIndex = answer.Index };
            answer = await server
                .ReadAsync(key, again, TestContext.Current.CancellationToken)
                .AsTask()
                .WaitAsync(limit, TestContext.Current.CancellationToken);
        }

        Assert.Empty(absent.Entries);
        Assert.True(answer.Index > absent.Index);
        var entry = Assert.Single(answer.Entries);
        Assert.Equal(value, entry.Value);
    }

    [Fact]
    public async Task ReadAsync_ClosedPort_IsUnavailableAndKnown()
    {
        var server = CreateServer(ClosedAddress, null);
        var key = NewKey("seam");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.ReadAsync(key, default, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region TransactAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task TransactAsync_CheckNotExistsAndSetOnAnAbsentKey_Applies(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var key = NewKey("seam");
        var operations = CheckNotExistsAndSet(key);

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.True(outcome.Applied);
        Assert.Empty(outcome.Errors);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task TransactAsync_CheckNotExistsAndSetOnAStoredKey_IsRefusedAtTheCheck(
        string release
    )
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var key = NewKey("seam");
        var operations = CheckNotExistsAndSet(key);
        byte[] stored = [2];
        await server.PutAsync(key, stored, TestContext.Current.CancellationToken);

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.False(outcome.Applied);
        var error = Assert.Single(outcome.Errors);
        Assert.Equal(0, error.OpIndex);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task TransactAsync_ReadOnlyGetOrEmpty_ReadsTheValue(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var key = NewKey("seam");
        byte[] value = [1, 2];
        var get = new ConsulTxnKv { Verb = ConsulTxnKv.Verbs.GetOrEmpty, Key = key };
        ConsulTxnKv[] operations = [get];
        await server.PutAsync(key, value, TestContext.Current.CancellationToken);

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.True(outcome.Applied);
        var entry = Assert.Single(outcome.Results);
        Assert.Equal(value, entry.Value);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task TransactAsync_With64Sets_AppliesThem(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var prefix = NewKey("seam");
        var operations = new ConsulTxnKv[ConsulServer.MaxOperations];
        for (var index = 0; index < operations.Length; index++)
        {
            operations[index] = new ConsulTxnKv
            {
                Verb = ConsulTxnKv.Verbs.Set,
                Key = $"{prefix}{index}",
                Value = [(byte)index],
            };
        }

        var outcome = await server.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.True(outcome.Applied);
        Assert.Equal(operations.Length, outcome.Results.Length);
    }

    #endregion

    #region Session Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadSessionAsync_LiveSession_ReadsIt(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var id = await CreateLiveSessionAsync(server, TestContext.Current.CancellationToken);

        var read = await server.ReadSessionAsync(id, null, TestContext.Current.CancellationToken);

        Assert.NotNull(read.Session);
        Assert.Equal(id, read.Session.Id);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RenewSessionAsync_LiveSession_ReadsItsTimeToLive(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var id = await CreateLiveSessionAsync(server, TestContext.Current.CancellationToken);

        var renewed = await server.RenewSessionAsync(id, TestContext.Current.CancellationToken);

        Assert.NotNull(renewed);
        Assert.Equal("10s", renewed.Ttl);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task DestroySessionAsync_LiveSession_DestroysIt(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var id = await CreateLiveSessionAsync(server, TestContext.Current.CancellationToken);

        var destroyed = await server.DestroySessionAsync(id, TestContext.Current.CancellationToken);
        var read = await server.ReadSessionAsync(id, null, TestContext.Current.CancellationToken);

        Assert.True(destroyed);
        Assert.Null(read.Session);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task RenewSessionAsync_DestroyedSession_IsNull(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);
        var id = await CreateLiveSessionAsync(server, TestContext.Current.CancellationToken);
        await server.DestroySessionAsync(id, TestContext.Current.CancellationToken);

        var renewed = await server.RenewSessionAsync(id, TestContext.Current.CancellationToken);

        Assert.Null(renewed);
    }

    #endregion

    #region Status Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task LeaderAsync_Cluster_NamesALeader(string release)
    {
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Address, null);

        var leader = await server.LeaderAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(leader);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task PeersAsync_Cluster_ListsThreePeers(string release)
    {
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Address, null);

        var peers = await server.PeersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, peers.Length);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task PeersAsync_Single_ListsOnePeer(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Address, ConsulCluster.Token);

        var peers = await server.PeersAsync(TestContext.Current.CancellationToken);

        Assert.Single(peers);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task VersionAsync_Cluster_NamesTheRelease(string release)
    {
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Address, null);

        var version = await server.VersionAsync(TestContext.Current.CancellationToken);

        Assert.Equal(release, version.HumanVersion);
    }

    #endregion
}
