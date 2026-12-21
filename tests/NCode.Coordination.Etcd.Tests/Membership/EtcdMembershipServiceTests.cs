// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Membership.Tests;

public sealed class EtcdMembershipServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static SessionId Unissued { get; } = new(Keyspace, "session-1");

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdPolling CreatePolling() => new(TimeProvider.System);

    private static EtcdConflicts CreateConflicts()
    {
        var start = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, time, jitter);
    }

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdMembershipService CreateService()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();
        var polling = CreatePolling();

        return new EtcdMembershipService(server, keys, conflicts, polling);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var keys = CreateKeys();
        var conflicts = CreateConflicts();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(null!, keys, conflicts, polling)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var conflicts = CreateConflicts();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, null!, conflicts, polling)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();
        var polling = CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, keys, null!, polling)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPolling_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, keys, conflicts, null!)
        );

        Assert.Equal("polling", exception.ParamName);
    }

    #endregion

    #region JoinAsync Tests

    [Fact]
    public async Task JoinAsync_NullGroup_Throws()
    {
        var service = CreateService();
        var member = new Member(Unissued, "a", "10.0.0.4:5000");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.JoinAsync(null!, member, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public async Task JoinAsync_NullMember_Throws()
    {
        var service = CreateService();
        var group = Keyspace.CreateKey("group");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.JoinAsync(group, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("member", exception.ParamName);
    }

    [Fact]
    public async Task JoinAsync_SessionTheProviderNeverIssued_ReturnsSessionEndedWithoutARequest()
    {
        var service = CreateService();
        var group = Keyspace.CreateKey("group");
        var member = new Member(Unissued, "a", "10.0.0.4:5000");

        var status = await service.JoinAsync(
            group,
            member,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.SessionEnded, status);
    }

    #endregion

    #region LeaveAsync Tests

    [Fact]
    public async Task LeaveAsync_NullGroup_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .LeaveAsync(null!, Unissued, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public async Task LeaveAsync_NullSession_Throws()
    {
        var service = CreateService();
        var group = Keyspace.CreateKey("group");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.LeaveAsync(group, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task LeaveAsync_SessionTheProviderNeverIssued_SendsNothing()
    {
        var service = CreateService();
        var group = Keyspace.CreateKey("group");

        await service.LeaveAsync(group, Unissued, null, TestContext.Current.CancellationToken);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullGroup_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReadAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("group", exception.ParamName);
    }

    #endregion

    #region WatchAsync Tests

    [Fact]
    public void WatchAsync_NullGroup_Throws()
    {
        var service = CreateService();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public async Task WatchAsync_AReadWhoseKeysAndRevisionsAreUnchanged_DecodesNoValue()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var readable = Convert.ToBase64String("""{"v":1,"node":"a","address":"10.0.0.4:5000"}"""u8);
        var moved = Convert.ToBase64String("""{"v":1,"node":"a","address":"10.0.0.5:5000"}"""u8);
        var server = EtcdScriptedServers.Create(
            Scope,
            $$"""{"header":{"revision":"8"},"kvs":[{"key":"YQ==","value":"{{readable}}","create_revision":"8","mod_revision":"8","version":"1","lease":"171"}],"count":"1"}""",
            """{"header":{"revision":"9"},"kvs":[{"key":"YQ==","value":"AA==","create_revision":"8","mod_revision":"8","version":"1","lease":"171"}],"count":"1"}""",
            $$"""{"header":{"revision":"10"},"kvs":[{"key":"YQ==","value":"{{moved}}","create_revision":"8","mod_revision":"10","version":"2","lease":"171"}],"count":"1"}"""
        );
        var keys = CreateKeys();
        var conflicts = CreateConflicts();
        var time = new EtcdImmediateTime();
        var polling = new EtcdPolling(time);
        var service = new EtcdMembershipService(server, keys, conflicts, polling);
        var group = Keyspace.CreateKey("group");

        await using var views = service
            .WatchAsync(group, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        var started = await views.MoveNextAsync();
        var changed = await views.MoveNextAsync();

        Assert.True(started);
        Assert.True(changed);
        var member = Assert.Single(views.Current.Members);
        Assert.Equal("10.0.0.5:5000", member.Address);
    }

    #endregion
}
