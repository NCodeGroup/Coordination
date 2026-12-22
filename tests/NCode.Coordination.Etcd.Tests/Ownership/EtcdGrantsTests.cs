// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Records;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Ownership.Tests;

public sealed class EtcdGrantsTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static TimeSpan Duration { get; } = TimeSpan.FromSeconds(30);

    private static TimeToLive TimeToLive { get; } = new(Duration);

    private static string Base64(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);

        return Convert.ToBase64String(bytes);
    }

    private static EtcdHeldGrant CreateHeld()
    {
        var resource = Keyspace.CreateKey("resource");
        var keys = EtcdTestScope.CreateKeys();
        var name = keys.ForKey(resource, EtcdKeys.Leases);
        var owner = new OwnerToken("o1");
        var fencingToken = new FencingToken(7);

        return new EtcdHeldGrant(name, owner, fencingToken);
    }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdGrants CreateGrants(params IEnumerable<string> answers)
    {
        var server = EtcdScriptedServers.Create(Scope, answers);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();

        return new EtcdGrants(server, leases, keys, conflicts);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdGrants(null!, leases, keys, conflicts)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullLeases_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdGrants(server, null!, keys, conflicts)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = EtcdTestScope.CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdGrants(server, leases, null!, conflicts)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = EtcdTestScope.CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdGrants(server, leases, keys, null!)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    #endregion

    #region CreateAsync Tests

    [Fact]
    public async Task CreateAsync_NullGrant_Throws()
    {
        var grants = CreateGrants();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.CreateAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task CreateAsync_AFailedTransactionThatReadsNoHolder_ThrowsUnavailable()
    {
        var grants = CreateGrants(
            """{"ID":"171","TTL":"33"}""",
            """{"header":{"revision":"5"},"succeeded":false,"responses":[{"response_range":{"header":{"revision":"5"}}}]}"""
        );
        var resource = Keyspace.CreateKey("resource");
        var keys = EtcdTestScope.CreateKeys();
        var name = keys.ForKey(resource, EtcdKeys.Leases);
        var terms = LeaseTerms.ForTimeToLive(TimeToLive);
        var grant = new EtcdNewGrant(resource, name, [1], terms);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            grants.CreateAsync(grant, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    #region RenewAsync Tests

    [Fact]
    public async Task RenewAsync_NullHeld_Throws()
    {
        var grants = CreateGrants();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.RenewAsync(null!, TimeToLive, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("held", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_NullTimeToLive_Throws()
    {
        var grants = CreateGrants();
        var held = CreateHeld();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.RenewAsync(held, null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    #endregion

    #region ReleaseAsync Tests

    [Fact]
    public async Task ReleaseAsync_NullHeld_Throws()
    {
        var grants = CreateGrants();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.ReleaseAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("held", exception.ParamName);
    }

    [Fact]
    public async Task ReleaseAsync_AKeyOfTheTokenWithAnotherOwner_ReturnsFalse()
    {
        var value = Base64("""{"v":1,"owner":"o2"}""");
        var grants = CreateGrants(
            $$"""{"header":{"revision":"9"},"kvs":[{"key":"YQ==","value":"{{value}}","create_revision":"7","mod_revision":"8","version":"2","lease":"0"}],"count":"1"}"""
        );
        var held = CreateHeld();

        var released = await grants.ReleaseAsync(held, TestContext.Current.CancellationToken);

        Assert.False(released);
    }

    #endregion

    #region AcquireSlotAsync Tests

    [Fact]
    public async Task AcquireSlotAsync_NullRequest_Throws()
    {
        var grants = CreateGrants();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.AcquireSlotAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("request", exception.ParamName);
    }

    #endregion

    #region ReadFullRevisionAsync Tests

    [Fact]
    public async Task ReadFullRevisionAsync_NullResource_Throws()
    {
        var grants = CreateGrants();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.ReadFullRevisionAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("resource", exception.ParamName);
    }

    [Theory]
    [InlineData("1", null)]
    [InlineData("2", 9L)]
    public async Task ReadFullRevisionAsync_CountOfTheHeldSlots_ReadsTheRevisionOnlyAtTheCapacity(
        string count,
        long? expected
    )
    {
        var slot = Convert.ToBase64String("""{"v":1,"owner":"o1","slot":0,"capacity":2}"""u8);
        var grants = CreateGrants(
            $$"""{"header":{"revision":"9"},"kvs":[{"key":"YQ==","value":"{{slot}}","create_revision":"7","mod_revision":"7","version":"1","lease":"0"}],"more":true,"count":"{{count}}"}"""
        );
        var resource = Keyspace.CreateKey("resource");

        var revision = await grants.ReadFullRevisionAsync(
            resource,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(expected, revision);
    }

    [Fact]
    public async Task ReadFullRevisionAsync_NoSlot_ReadsNull()
    {
        var grants = CreateGrants("""{"header":{"revision":"9"}}""");
        var resource = Keyspace.CreateKey("resource");

        var revision = await grants.ReadFullRevisionAsync(
            resource,
            TestContext.Current.CancellationToken
        );

        Assert.Null(revision);
    }

    [Fact]
    public async Task ReadFullRevisionAsync_EverySlotHeldWithNoRevision_IsUnavailableAndKnown()
    {
        var slot = Convert.ToBase64String("""{"v":1,"owner":"o1","slot":0,"capacity":1}"""u8);
        var grants = CreateGrants(
            $$"""{"kvs":[{"key":"YQ==","value":"{{slot}}","create_revision":"7","mod_revision":"7","version":"1","lease":"0"}],"count":"1"}"""
        );
        var resource = Keyspace.CreateKey("resource");

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            grants.ReadFullRevisionAsync(resource, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.NoRevisionMessage, exception.Message);
    }

    #endregion

    #region SlotRange Tests

    [Fact]
    public void SlotRange_NullResource_Throws()
    {
        var grants = CreateGrants();

        var exception = Assert.Throws<ArgumentNullException>(() => grants.SlotRange(null!));

        Assert.Equal("resource", exception.ParamName);
    }

    [Fact]
    public void SlotRange_ASemaphore_CoversEveryKeyUnderItsName()
    {
        var grants = CreateGrants();
        var keys = EtcdTestScope.CreateKeys();
        var resource = Keyspace.CreateKey("resource");
        var start = keys.ForOwnKeys(resource, EtcdKeys.Semaphores);
        var end = EtcdKeys.RangeEnd(start);

        var range = grants.SlotRange(resource);

        Assert.Equal(start, range.Start);
        Assert.Equal(end, range.End);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullName_Throws()
    {
        var grants = CreateGrants();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grants.ReadAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("name", exception.ParamName);
    }

    #endregion
}
