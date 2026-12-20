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

    private Keyspace Keyspace { get; } = new("tests", Guid.NewGuid());

    private EtcdKeys Keys { get; } = new(KeyPrefix);

    public void Dispose() => Scope.Dispose();

    private (EtcdServer Server, EtcdRecordService Service) CreateAt(ImmutableArray<Uri> endpoints)
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix);
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, User);
        Scope.Own(server);
        Scope.Own(transport);

        var leases = new EtcdLeases(server, TimeProvider.System);
        var service = new EtcdRecordService(server, leases, Keys);

        return (server, service);
    }

    private (EtcdServer Server, EtcdRecordService Service) Create(string release) =>
        CreateAt(servers.Single(release).Endpoints);

    private (EtcdServer Server, EtcdRecordService Service) CreateUnreached() =>
        CreateAt([new Uri("http://127.0.0.1:1/")]);

    #region CreateAsync Tests

    [Fact]
    public async Task CreateAsync_BoundToASession_ThrowsUnsupported()
    {
        var (_, service) = CreateUnreached();
        var key = new CoordinationKey(Keyspace, "cfg");
        var lifetime = RecordLifetime.ForSession(new SessionId(Keyspace, "session-1"));

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.CreateAsync(
                key,
                new byte[] { 1 },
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
        var lifetime = RecordLifetime.ForSession(new SessionId(Keyspace, "session-1"));

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await service.CompareAndSwapAsync(
                key,
                new Revision(1),
                new byte[] { 1 },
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
            new byte[] { 1 },
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        await service.CreateAsync(
            child,
            new byte[] { 2 },
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );

        var first = await service.ListAsync(
            prefix,
            new RecordPageRequest(1),
            null,
            cancellationToken
        );
        var second = await service.ListAsync(
            prefix,
            new RecordPageRequest(1) { ContinuationToken = first.ContinuationToken },
            null,
            cancellationToken
        );

        Assert.Equal(prefix.Segments, Assert.Single(first.Records).Key.Segments);
        Assert.Equal("/", first.ContinuationToken);
        Assert.Equal(child.Segments, Assert.Single(second.Records).Key.Segments);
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
