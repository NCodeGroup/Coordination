// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Transactions.Tests;

public sealed class EtcdTransactionServiceTests(EtcdServers servers) : IDisposable
{
    private EtcdTestScope Scope { get; } = new();

    private Keyspace Keyspace { get; } = CreateKeyspace();

    private EtcdKeys Keys { get; } = new(KeyPrefix);

    public void Dispose() => Scope.Dispose();

    /// <summary>
    /// Creates a keyspace of a new identity, so each test instance keeps its own keys.
    /// </summary>
    /// <returns>The keyspace.</returns>
    private static Keyspace CreateKeyspace()
    {
        var id = Guid.NewGuid();
        return new Keyspace("tests", id);
    }

    private (EtcdServer Server, EtcdTransactionService Service) CreateAt(
        ImmutableArray<Uri> endpoints
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix);
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, User);
        Scope.Own(server);
        Scope.Own(transport);

        var leases = new EtcdLeases(server, TimeProvider.System);
        var service = new EtcdTransactionService(server, leases, Keys);

        return (server, service);
    }

    private (EtcdServer Server, EtcdTransactionService Service) Create(string release)
    {
        var single = servers.Single(release);
        return CreateAt(single.Endpoints);
    }

    private (EtcdServer Server, EtcdTransactionService Service) CreateUnreached()
    {
        var endpoint = new Uri("http://127.0.0.1:1/");
        return CreateAt([endpoint]);
    }

    private async Task<long> LeaseOfAsync(
        EtcdServer server,
        CoordinationKey key,
        CancellationToken cancellationToken
    )
    {
        var name = Keys.ForKey(key, EtcdKeys.Records);
        var request = new EtcdRangeRequest { Key = name };
        var response = await server.RangeAsync(request, cancellationToken);

        return Assert.Single(response.Kvs).Lease;
    }

    #region ExecuteAsync Tests

    [Fact]
    public async Task ExecuteAsync_NullTransaction_Throws()
    {
        var (_, service) = CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await service.ExecuteAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("transaction", exception.ParamName);
    }

    [Fact]
    public async Task ExecuteAsync_APutBoundToASession_ThrowsUnsupported()
    {
        var (_, service) = CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "session-1");
        var lifetime = RecordLifetime.ForSession(session);
        var absent = RecordCondition.Absent(key);
        var put = RecordWrite.Put(key, (byte[])[1], lifetime);
        var transaction = new RecordTransaction([absent], [put]);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ExecuteAsync(transaction, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdRecordService.SessionsNotBuiltMessage, exception.Message);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ExecuteAsync_PutsOfTwoTimesToLive_AttachesEachToALeaseOfItsOwn(string release)
    {
        var (server, service) = Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var a = new CoordinationKey(Keyspace, "a");
        var b = new CoordinationKey(Keyspace, "b");
        var c = new CoordinationKey(Keyspace, "c");
        var absentA = RecordCondition.Absent(a);
        var absentB = RecordCondition.Absent(b);
        var absentC = RecordCondition.Absent(c);
        var twoSeconds = TimeSpan.FromSeconds(2);
        var twoToLive = new TimeToLive(twoSeconds);
        var twoLifetime = RecordLifetime.ForTimeToLive(twoToLive);
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var sixteenToLive = new TimeToLive(sixteenSeconds);
        var sixteenLifetime = RecordLifetime.ForTimeToLive(sixteenToLive);
        var putA = RecordWrite.Put(a, (byte[])[1], twoLifetime);
        var putB = RecordWrite.Put(b, (byte[])[2], sixteenLifetime);
        var putC = RecordWrite.Put(c, (byte[])[3], RecordLifetime.Persistent);
        var transaction = new RecordTransaction([absentA, absentB, absentC], [putA, putB, putC]);

        var result = await service.ExecuteAsync(transaction, null, cancellationToken);

        Assert.True(result.Succeeded);
        var leaseA = await LeaseOfAsync(server, a, cancellationToken);
        var leaseB = await LeaseOfAsync(server, b, cancellationToken);
        var leaseC = await LeaseOfAsync(server, c, cancellationToken);
        Assert.NotEqual(0, leaseA);
        Assert.NotEqual(0, leaseB);
        Assert.NotEqual(leaseA, leaseB);
        Assert.Equal(0, leaseC);
    }

    #endregion
}
