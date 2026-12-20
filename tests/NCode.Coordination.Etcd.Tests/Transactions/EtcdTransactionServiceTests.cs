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

    private Keyspace Keyspace { get; } = new("tests", Guid.NewGuid());

    private EtcdKeys Keys { get; } = new(KeyPrefix);

    public void Dispose() => Scope.Dispose();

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

    private (EtcdServer Server, EtcdTransactionService Service) Create(string release) =>
        CreateAt(servers.Single(release).Endpoints);

    private (EtcdServer Server, EtcdTransactionService Service) CreateUnreached() =>
        CreateAt([new Uri("http://127.0.0.1:1/")]);

    private async Task<long> LeaseOfAsync(
        EtcdServer server,
        CoordinationKey key,
        CancellationToken cancellationToken
    )
    {
        var response = await server.RangeAsync(
            new EtcdRangeRequest { Key = Keys.ForKey(key, EtcdKeys.Records) },
            cancellationToken
        );

        return Assert.Single(response.Kvs).Lease;
    }

    #region ExecuteAsync Tests

    [Fact]
    public async Task ExecuteAsync_APutBoundToASession_ThrowsUnsupported()
    {
        var (_, service) = CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var lifetime = RecordLifetime.ForSession(new SessionId(Keyspace, "session-1"));
        var transaction = new RecordTransaction(
            [RecordCondition.Absent(key)],
            [RecordWrite.Put(key, new byte[] { 1 }, lifetime)]
        );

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
        var transaction = new RecordTransaction(
            [RecordCondition.Absent(a), RecordCondition.Absent(b), RecordCondition.Absent(c)],
            [
                RecordWrite.Put(
                    a,
                    new byte[] { 1 },
                    RecordLifetime.ForTimeToLive(new TimeToLive(TimeSpan.FromSeconds(2)))
                ),
                RecordWrite.Put(
                    b,
                    new byte[] { 2 },
                    RecordLifetime.ForTimeToLive(new TimeToLive(TimeSpan.FromSeconds(16)))
                ),
                RecordWrite.Put(c, new byte[] { 3 }, RecordLifetime.Persistent),
            ]
        );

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
