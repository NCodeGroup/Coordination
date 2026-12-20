// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Leases.Tests;

public sealed class EtcdLeasesTests(EtcdServers servers) : IDisposable
{
    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private (EtcdServer Server, EtcdLeases Leases) Create(string release, TimeProvider? time = null)
    {
        var endpoints = servers.Single(release).Endpoints;

        return CreateAt(endpoints, time ?? TimeProvider.System);
    }

    private EtcdLeases CreateUnreached()
    {
        // Every test that calls this throws in a guard before the seam sends anything, so no request reaches the
        // endpoint.
        var endpoint = new Uri("http://127.0.0.1:2379/");
        var (_, leases) = CreateAt([endpoint], TimeProvider.System);

        return leases;
    }

    /// <summary>
    /// Creates the lease layer over a seam without a user, whose every request is answered with 404, as etcd
    /// answers a request that names a lease it no longer knows.
    /// </summary>
    private EtcdLeases CreateLeaseNotFound()
    {
        var endpoint = new Uri("http://127.0.0.1:2379/");
        var settings = new EtcdSettings([endpoint], KeyPrefix);
        var handler = new LeaseNotFoundHandler();
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var server = new EtcdServer(transport, settings, null);
        Scope.Own(server);
        Scope.Own(transport);
        Scope.Own(client);

        return new EtcdLeases(server, TimeProvider.System);
    }

    /// <summary>
    /// Creates the seam to the endpoints, as the test's user, and the lease layer over it.
    /// </summary>
    private (EtcdServer Server, EtcdLeases Leases) CreateAt(
        ImmutableArray<Uri> endpoints,
        TimeProvider time
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix);
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, User);
        Scope.Own(server);
        Scope.Own(transport);

        var leases = new EtcdLeases(server, time);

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

    private static async ValueTask<bool> ExistsAsync(
        EtcdServer server,
        byte[] key,
        CancellationToken cancellationToken
    )
    {
        var range = new EtcdRangeRequest { Key = key };
        var response = await server.RangeAsync(range, cancellationToken);

        return response.Kvs.Length > 0;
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
    public async Task KeepAliveAsync_LiveLease_RenewsToThirtySeconds(string release)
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

    [Fact]
    public async Task KeepAliveAsync_WhenEtcdAnswersNotFound_ReturnsNull()
    {
        var leases = CreateLeaseNotFound();

        var renewed = await leases.KeepAliveAsync(7, TestContext.Current.CancellationToken);

        Assert.Null(renewed);
    }

    #endregion

    #region TimeToLiveAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TimeToLiveAsync_LiveLease_ReturnsOneToThirtySeconds(string release)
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

    [Fact]
    public async Task TimeToLiveAsync_WhenEtcdAnswersNotFound_ReturnsNull()
    {
        var leases = CreateLeaseNotFound();

        var live = await leases.TimeToLiveAsync(7, TestContext.Current.CancellationToken);

        Assert.Null(live);
    }

    #endregion

    #region RevokeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RevokeAsync_LiveLease_ReturnsTrue(string release)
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
        var key = NewKey("lease");
        var twoSeconds = TimeSpan.FromSeconds(2);
        var limit = TimeSpan.FromSeconds(15);
        var timeToLive = new TimeToLive(twoSeconds);
        var put = PutWith(server, key);

        var id = await leases.AttachAsync(timeToLive, put, TestContext.Current.CancellationToken);
        var present = await ExistsAsync(server, key, TestContext.Current.CancellationToken);
        var live = await leases.TimeToLiveAsync(id, TestContext.Current.CancellationToken);
        // Only etcd's own clock ends the lease, and no fake clock reaches it, so the test polls the server, with a
        // deadline, until the key is gone.
        var elapsed = Stopwatch.StartNew();
        while (await ExistsAsync(server, key, TestContext.Current.CancellationToken))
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
        var firstKey = NewKey("lease");
        var secondKey = NewKey("lease");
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
        var firstKey = NewKey("lease");
        var secondKey = NewKey("lease");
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
        var firstKey = NewKey("lease");
        var secondKey = NewKey("lease");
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

    [Fact]
    public async Task AttachAsync_NullTimeToLive_Throws()
    {
        var leases = CreateUnreached();
        Func<long, CancellationToken, ValueTask<long>> write = (id, _) => ValueTask.FromResult(id);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            leases.AttachAsync(null!, write, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task AttachAsync_NullWrite_Throws()
    {
        var leases = CreateUnreached();
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var timeToLive = new TimeToLive(sixteenSeconds);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            leases
                .AttachAsync<long>(timeToLive, null!, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("write", exception.ParamName);
    }

    #endregion

    #region AttachEachAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachEachAsync_ForTwoTimesToLive_GivesEachALeaseOfItsSeconds(string release)
    {
        var (_, leases) = Create(release);
        var two = TimeSpan.FromSeconds(2);
        var sixteen = TimeSpan.FromSeconds(16);
        var fifteenAndAHalf = TimeSpan.FromSeconds(15.5);
        TimeToLive[] timesToLive = [new(two), new(sixteen), new(fifteenAndAHalf)];

        var ids = await leases.AttachEachAsync<IReadOnlyDictionary<long, long>>(
            timesToLive,
            (leased, _) =>
            {
                var copy = leased.ToDictionary();
                return ValueTask.FromResult<IReadOnlyDictionary<long, long>>(copy);
            },
            TestContext.Current.CancellationToken
        );
        var first = await leases.TimeToLiveAsync(ids[2], TestContext.Current.CancellationToken);
        var second = await leases.TimeToLiveAsync(ids[16], TestContext.Current.CancellationToken);

        var orderedKeys = ids.Keys.Order();
        Assert.Equal([2L, 16L], orderedKeys);
        Assert.NotEqual(ids[2], ids[16]);
        Assert.NotNull(first);
        Assert.InRange(first.Value, 1, 2);
        Assert.NotNull(second);
        Assert.InRange(second.Value, 15, 18);
        Assert.Equal(1, leases.Pool.Count);
    }

    [Fact]
    public async Task AttachEachAsync_NoTimeToLive_RunsTheWriteWithNoLease()
    {
        var leases = CreateUnreached();

        var ids = await leases.AttachEachAsync<IReadOnlyDictionary<long, long>>(
            [],
            (leased, _) =>
            {
                var copy = leased.ToDictionary();
                return ValueTask.FromResult<IReadOnlyDictionary<long, long>>(copy);
            },
            TestContext.Current.CancellationToken
        );

        Assert.Empty(ids);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachEachAsync_WhenALeaseAlwaysEnds_RunsTheWriteTwiceAndIsUnavailable(
        string release
    )
    {
        var (_, leases) = Create(release);
        var sixteenSeconds = TimeSpan.FromSeconds(16);
        var timeToLive = new TimeToLive(sixteenSeconds);
        var runs = 0;

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            leases
                .AttachEachAsync<long>(
                    [timeToLive],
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
        Assert.Equal(0, leases.Pool.Count);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AttachEachAsync_WhenALeaseEndsOnce_RunsTheWriteAgainWithNewLeases(
        string release
    )
    {
        const string written = "written";
        // A fake clock keeps the pooled lease's remaining term at the 18 seconds etcd granted, so the pool finds it.
        var start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var (_, leases) = Create(release, time);
        var two = TimeSpan.FromSeconds(2);
        var sixteen = TimeSpan.FromSeconds(16);
        TimeToLive[] timesToLive = [new(two), new(sixteen)];
        List<Dictionary<long, long>> runs = [];

        var result = await leases.AttachEachAsync<string>(
            timesToLive,
            (leased, _) =>
            {
                var copy = leased.ToDictionary();
                runs.Add(copy);
                if (runs.Count == 1)
                {
                    var gone = new EtcdLeaseNotFoundException("The lease is gone.");
                    return ValueTask.FromException<string>(gone);
                }

                return ValueTask.FromResult(written);
            },
            TestContext.Current.CancellationToken
        );
        var found = leases.Pool.TryFind(16, out var pooled);

        Assert.Equal(written, result);
        Assert.Equal(2, runs.Count);
        var first = runs[0];
        var second = runs[1];
        Assert.NotEqual(first[2], second[2]);
        Assert.NotEqual(first[16], second[16]);
        Assert.True(found);
        Assert.NotNull(pooled);
        Assert.Equal(second[16], pooled.Id);
        Assert.Equal(1, leases.Pool.Count);
    }

    [Fact]
    public async Task AttachEachAsync_ANullTimeToLive_Throws()
    {
        var leases = CreateUnreached();
        TimeToLive[] timesToLive = [null!];
        Func<IReadOnlyDictionary<long, long>, CancellationToken, ValueTask<int>> write = (ids, _) =>
            ValueTask.FromResult(ids.Count);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            leases
                .AttachEachAsync(timesToLive, write, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timesToLive", exception.ParamName);
    }

    [Fact]
    public async Task AttachEachAsync_NullTimesToLive_Throws()
    {
        var leases = CreateUnreached();
        Func<IReadOnlyDictionary<long, long>, CancellationToken, ValueTask<int>> write = (ids, _) =>
            ValueTask.FromResult(ids.Count);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            leases.AttachEachAsync(null!, write, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timesToLive", exception.ParamName);
    }

    [Fact]
    public async Task AttachEachAsync_NullWrite_Throws()
    {
        var leases = CreateUnreached();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            leases.AttachEachAsync<int>([], null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("write", exception.ParamName);
    }

    #endregion

    /// <summary>
    /// Answers every request with 404 and the error that etcd gives for a lease it no longer knows.
    /// </summary>
    private sealed class LeaseNotFoundHandler : HttpMessageHandler
    {
        private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            const string json = """{"code":5,"message":"etcdserver: requested lease not found"}""";
            var content = new StringContent(json, StrictUtf8, "application/json");
            var response = new HttpResponseMessage(HttpStatusCode.NotFound) { Content = content };

            return Task.FromResult(response);
        }
    }
}
