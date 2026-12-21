// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Transactions.Tests;

public sealed class EtcdTransactionServiceTests(EtcdServers servers) : IDisposable
{
    private EtcdServiceSetup<EtcdTransactionService> Setup { get; } =
        new(servers, (server, leases, keys) => new EtcdTransactionService(server, leases, keys));

    private Keyspace Keyspace => Setup.Keyspace;

    private EtcdKeys Keys => Setup.Keys;

    public void Dispose() => Setup.Dispose();

    private async ValueTask<long> LeaseOfAsync(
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
        var (_, service) = Setup.CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await service.ExecuteAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("transaction", exception.ParamName);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ExecuteAsync_APutBoundToASessionTheProviderNeverIssued_ReturnsSessionEnded(
        string release
    )
    {
        var (server, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "session-1");
        var lifetime = RecordLifetime.ForSession(session);
        var absent = RecordCondition.Absent(key);
        var put = RecordWrite.Put(key, (byte[])[1], lifetime);
        var transaction = new RecordTransaction([absent], [put]);

        var result = await service.ExecuteAsync(transaction, null, cancellationToken);

        Assert.Equal(TransactionStatus.SessionEnded, result.Status);
        var name = Keys.ForKey(key, EtcdKeys.Records);
        var request = new EtcdRangeRequest { Key = name };
        var response = await server.RangeAsync(request, cancellationToken);
        Assert.Empty(response.Kvs);
    }

    [Fact]
    public async Task ExecuteAsync_AnAnswerWithoutTheNestedResult_IsUnavailableAndUnknown()
    {
        var scope = new EtcdTestScope();
        using var owned = scope;
        var server = EtcdScriptedServers.Create(
            scope,
            """{"header":{"revision":"5"},"succeeded":true,"responses":[]}"""
        );
        var leases = new EtcdLeases(server, TimeProvider.System);
        var service = new EtcdTransactionService(server, leases, Keys);
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "00000000000000ab");
        var lifetime = RecordLifetime.ForSession(session);
        var put = RecordWrite.Put(key, (byte[])[1], lifetime);
        var transaction = new RecordTransaction([], [put]);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ExecuteAsync(transaction, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ExecuteAsync_PutsOfTwoTimesToLive_AttachesEachToALeaseOfItsOwn(string release)
    {
        var (server, service) = Setup.Create(release);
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
