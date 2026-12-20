// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordServiceTests(EtcdServers servers) : IDisposable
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

    private (EtcdServer Server, EtcdRecordService Service) CreateAt(
        ImmutableArray<Uri> endpoints,
        int maxResponseBytes = EtcdSettings.DefaultMaxResponseBytes
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix)
        {
            MaxResponseBytes = maxResponseBytes,
        };
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, User);
        Scope.Own(server);
        Scope.Own(transport);

        var leases = new EtcdLeases(server, TimeProvider.System);
        var service = new EtcdRecordService(server, leases, Keys);

        return (server, service);
    }

    private (EtcdServer Server, EtcdRecordService Service) Create(string release)
    {
        var single = servers.Single(release);
        return CreateAt(single.Endpoints);
    }

    private (EtcdServer Server, EtcdRecordService Service) CreateUnreached()
    {
        var endpoint = new Uri("http://127.0.0.1:1/");
        return CreateAt([endpoint]);
    }

    #region CreateAsync Tests

    [Fact]
    public async Task CreateAsync_BoundToASession_ThrowsUnsupported()
    {
        var (_, service) = CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "session-1");
        var lifetime = RecordLifetime.ForSession(session);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.CreateAsync(
                key,
                (byte[])[1],
                lifetime,
                null,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdRecordService.SessionsNotBuiltMessage, exception.Message);
    }

    #endregion

    #region CompareAndSwapAsync Tests

    [Fact]
    public async Task CompareAndSwapAsync_BoundToASession_ThrowsUnsupported()
    {
        var (_, service) = CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var session = new SessionId(Keyspace, "session-1");
        var lifetime = RecordLifetime.ForSession(session);
        var revision = new Revision(1);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.CompareAndSwapAsync(
                key,
                revision,
                (byte[])[1],
                lifetime,
                null,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdRecordService.SessionsNotBuiltMessage, exception.Message);
    }

    #endregion

    #region ReadAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ReadAsync_AValueTheProviderDidNotWrite_IsUnavailableAndKnown(string release)
    {
        var (server, service) = Create(release);
        var key = new CoordinationKey(Keyspace, "cfg");
        var put = new EtcdPutRequest { Key = Keys.ForKey(key, EtcdKeys.Records), Value = [1] };
        await server.PutAsync(put, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.ReadAsync(key, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region TakeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TakeAsync_AValueTheProviderDidNotWrite_IsUnavailableAndUnknown(string release)
    {
        var (server, service) = Create(release);
        var key = new CoordinationKey(Keyspace, "cfg");
        var put = new EtcdPutRequest { Key = Keys.ForKey(key, EtcdKeys.Records), Value = [1] };
        await server.PutAsync(put, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.TakeAsync(key, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
    }

    #endregion

    #region ListAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ListAsync_APageOfThePrefixesOwnRecord_ContinuesAfterItsClosingSlash(
        string release
    )
    {
        var (_, service) = Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = new CoordinationKey(Keyspace, "cfg");
        var child = new CoordinationKey(Keyspace, "cfg", "a");
        await service.CreateAsync(
            prefix,
            (byte[])[1],
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        await service.CreateAsync(
            child,
            (byte[])[2],
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        var firstPage = new RecordPageRequest(1);

        var first = await service.ListAsync(prefix, firstPage, null, cancellationToken);
        var secondPage = new RecordPageRequest(1) { ContinuationToken = first.ContinuationToken };
        var second = await service.ListAsync(prefix, secondPage, null, cancellationToken);

        var firstRecord = Assert.Single(first.Records);
        var secondRecord = Assert.Single(second.Records);
        Assert.Equal(prefix.Segments, firstRecord.Key.Segments);
        Assert.Equal("/", first.ContinuationToken);
        Assert.Equal(child.Segments, secondRecord.Key.Segments);
        Assert.Null(second.ContinuationToken);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ListAsync_TheLargestValuesPastMaxResponseBytes_GivesShortPagesThatContinue(
        string release
    )
    {
        const int maxResponseBytes =
            EtcdRecordPages.AnswerOverheadBytes + (2 * EtcdRecordPages.MaxListedRecordBytes);
        const int count = 3;
        const int pageLimit = 10;
        var single = servers.Single(release);
        var (_, service) = CreateAt(single.Endpoints, maxResponseBytes);
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = new CoordinationKey(Keyspace, "big");
        var firstKey = new CoordinationKey(Keyspace, "big", 0);
        var secondKey = new CoordinationKey(Keyspace, "big", 1);
        var thirdKey = new CoordinationKey(Keyspace, "big", 2);
        var value = new byte[CoordinationLimits.MaxValueLength];
        for (var index = 0; index < count; index++)
        {
            var key = new CoordinationKey(Keyspace, "big", index);
            await service.CreateAsync(
                key,
                value,
                RecordLifetime.Persistent,
                null,
                cancellationToken
            );
        }

        var firstPage = new RecordPageRequest(pageLimit);
        var first = await service.ListAsync(prefix, firstPage, null, cancellationToken);
        var secondPage = new RecordPageRequest(pageLimit)
        {
            ContinuationToken = first.ContinuationToken,
        };
        var second = await service.ListAsync(prefix, secondPage, null, cancellationToken);

        Assert.Collection(
            first.Records,
            x => Assert.Equal(firstKey, x.Key),
            x => Assert.Equal(secondKey, x.Key)
        );
        Assert.NotNull(first.ContinuationToken);
        var last = Assert.Single(second.Records);
        Assert.Equal(thirdKey, last.Key);
        Assert.Null(second.ContinuationToken);
    }

    [Fact]
    public async Task ListAsync_ATokenNoListingIssued_Throws()
    {
        var (_, service) = CreateUnreached();
        var prefix = new CoordinationKey(Keyspace, "cfg");
        var page = new RecordPageRequest(1) { ContinuationToken = "tcfg" };

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.ListAsync(prefix, page, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("page", exception.ParamName);
    }

    #endregion
}
