// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Leases.Tests;

public sealed class EtcdLeasesTests(EtcdServers servers) : IDisposable
{
    private const string KeyPrefix = "ncode-coordination/";

    private static EtcdCredentials User { get; } = new(EtcdCluster.UserName, EtcdCluster.Password);

    private List<IDisposable> Disposables { get; } = [];

    public void Dispose()
    {
        foreach (var disposable in Disposables)
        {
            disposable.Dispose();
        }
    }

    private static byte[] NewKey()
    {
        var id = Guid.NewGuid().ToString("N");

        return Encoding.UTF8.GetBytes($"{KeyPrefix}lease/{id}/");
    }

    private (EtcdServer Server, EtcdLeases Leases) Create(string release, TimeProvider? time = null)
    {
        var endpoints = servers.Single(release).Endpoints;
        var settings = new EtcdSettings(endpoints, KeyPrefix);
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, User);
        Disposables.Add(server);
        Disposables.Add(transport);

        var leases = new EtcdLeases(server, time ?? TimeProvider.System);

        return (server, leases);
    }

    private static Func<long, CancellationToken, ValueTask<long>> PutWith(
        EtcdServer server,
        byte[] key
    ) =>
        async (id, cancellationToken) =>
        {
            var put = new EtcdPutRequest
            {
                Key = key,
                Value = [1],
                Lease = id,
            };
            await server.PutAsync(put, cancellationToken);

            return id;
        };

    private static async Task<bool> ExistsAsync(EtcdServer server, byte[] key)
    {
        var range = new EtcdRangeRequest { Key = key };
        var response = await server.RangeAsync(range, TestContext.Current.CancellationToken);

        return response.Kvs is { Length: > 0 };
    }

    #region GrantAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task GrantAsync_ForOneSecondOfTerm_GrantsTwoSeconds(string release)
    {
        var (_, leases) = Create(release);
        var term = TimeSpan.FromSeconds(1);
        var seconds = EtcdLeaseTerm.ToSeconds(term);

        var lease = await leases.GrantAsync(seconds, TestContext.Current.CancellationToken);

        Assert.Equal(2, lease.GrantedSeconds);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task GrantAsync_ForMoreSecondsThanEtcdAllows_IsLimitExceeded(string release)
    {
        var (_, leases) = Create(release);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            leases.GrantAsync(9_000_000_001, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region KeepAliveAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task KeepAliveAsync_ALiveLease_RenewsToThirtySeconds(string release)
    {
        var (_, leases) = Create(release);
        var lease = await leases.GrantAsync(30, TestContext.Current.CancellationToken);

        var renewed = await leases.KeepAliveAsync(lease.Id, TestContext.Current.CancellationToken);

        Assert.Equal(30, renewed);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task KeepAliveAsync_ARevokedLease_ReturnsNull(string release)
    {
        var (_, leases) = Create(release);
        var lease = await leases.GrantAsync(30, TestContext.Current.CancellationToken);
        await leases.RevokeAsync(lease.Id, TestContext.Current.CancellationToken);

        var renewed = await leases.KeepAliveAsync(lease.Id, TestContext.Current.CancellationToken);

        Assert.Null(renewed);
    }

    #endregion

    #region TimeToLiveAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TimeToLiveAsync_ALiveLease_ReturnsOneToThirtySeconds(string release)
    {
        var (_, leases) = Create(release);
        var lease = await leases.GrantAsync(30, TestContext.Current.CancellationToken);

        var live = await leases.TimeToLiveAsync(lease.Id, TestContext.Current.CancellationToken);

        Assert.NotNull(live);
        Assert.InRange(live.Value, 1, 30);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TimeToLiveAsync_ARevokedLease_ReturnsNull(string release)
    {
        var (_, leases) = Create(release);
        var lease = await leases.GrantAsync(30, TestContext.Current.CancellationToken);
        await leases.RevokeAsync(lease.Id, TestContext.Current.CancellationToken);

        var live = await leases.TimeToLiveAsync(lease.Id, TestContext.Current.CancellationToken);

        Assert.Null(live);
    }

    #endregion

    #region RevokeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RevokeAsync_ALiveLease_ReturnsTrue(string release)
    {
        var (_, leases) = Create(release);
        var lease = await leases.GrantAsync(30, TestContext.Current.CancellationToken);

        var revoked = await leases.RevokeAsync(lease.Id, TestContext.Current.CancellationToken);

        Assert.True(revoked);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RevokeAsync_ARevokedLease_ReturnsFalse(string release)
    {
        var (_, leases) = Create(release);
        var lease = await leases.GrantAsync(30, TestContext.Current.CancellationToken);
        await leases.RevokeAsync(lease.Id, TestContext.Current.CancellationToken);

        var revoked = await leases.RevokeAsync(lease.Id, TestContext.Current.CancellationToken);

        Assert.False(revoked);
    }

    #endregion

    #region AttachAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachAsync_ForTwoSeconds_WritesTheKeyUnderALeaseThatEndsWithinTwoSeconds(
        string release
    )
    {
        var (server, leases) = Create(release);
        var key = NewKey();
        var twoSeconds = TimeSpan.FromSeconds(2);
        var limit = TimeSpan.FromSeconds(15);
        var timeToLive = new TimeToLive(twoSeconds);
        var put = PutWith(server, key);

        var id = await leases.AttachAsync(timeToLive, put, TestContext.Current.CancellationToken);
        var present = await ExistsAsync(server, key);
        var live = await leases.TimeToLiveAsync(id, TestContext.Current.CancellationToken);
        var elapsed = Stopwatch.StartNew();
        while (await ExistsAsync(server, key))
        {
            Assert.True(elapsed.Elapsed < limit, "The key did not expire.");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.True(present);
        Assert.NotNull(live);
        Assert.InRange(live.Value, 1, 2);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachAsync_ForTwoWritesOfSixteenSeconds_SharesOneLease(string release)
    {
        var (server, leases) = Create(release);
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var timeToLive = new TimeToLive(sixteenSeconds);
        var firstKey = NewKey();
        var secondKey = NewKey();
        var firstPut = PutWith(server, firstKey);
        var secondPut = PutWith(server, secondKey);

        var first = await leases.AttachAsync(
            timeToLive,
            firstPut,
            TestContext.Current.CancellationToken
        );
        var second = await leases.AttachAsync(
            timeToLive,
            secondPut,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(first, second);
        Assert.Equal(1, leases.Pool.Count);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachAsync_AfterThePooledLeaseWasRevoked_WritesWithAnotherLease(
        string release
    )
    {
        var (server, leases) = Create(release);
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var timeToLive = new TimeToLive(sixteenSeconds);
        var firstKey = NewKey();
        var secondKey = NewKey();
        var firstPut = PutWith(server, firstKey);
        var secondPut = PutWith(server, secondKey);
        var first = await leases.AttachAsync(
            timeToLive,
            firstPut,
            TestContext.Current.CancellationToken
        );
        var revoked = await leases.RevokeAsync(first, TestContext.Current.CancellationToken);

        var second = await leases.AttachAsync(
            timeToLive,
            secondPut,
            TestContext.Current.CancellationToken
        );

        Assert.True(revoked);
        Assert.NotEqual(first, second);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachAsync_AfterThePooledLeaseEnded_DropsItFromThePool(string release)
    {
        var start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var (server, leases) = Create(release, time);
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var timeToLive = new TimeToLive(sixteenSeconds);
        var firstKey = NewKey();
        var secondKey = NewKey();
        var firstPut = PutWith(server, firstKey);
        var secondPut = PutWith(server, secondKey);
        var ended = TimeSpan.FromSeconds(20);
        await leases.AttachAsync(timeToLive, firstPut, TestContext.Current.CancellationToken);
        time.Advance(ended);

        await leases.AttachAsync(timeToLive, secondPut, TestContext.Current.CancellationToken);

        Assert.Equal(1, leases.Pool.Count);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachAsync_WhenTheLeaseAlwaysEnds_RunsTheWriteTwiceAndIsUnavailable(
        string release
    )
    {
        var (_, leases) = Create(release);
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var timeToLive = new TimeToLive(sixteenSeconds);
        var runs = 0;

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            leases
                .AttachAsync<long>(
                    timeToLive,
                    (_, _) =>
                    {
                        runs++;
                        var gone = new EtcdLeaseNotFoundException("The lease is gone.");
                        return ValueTask.FromException<long>(gone);
                    },
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal(2, runs);
        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdLeases.LeaseEndedMessage, exception.Message);
        Assert.IsType<EtcdLeaseNotFoundException>(exception.InnerException);
    }

    #endregion
}
