// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Membership.Tests;

public sealed class EtcdMembershipServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static SessionId Unissued { get; } = new(Keyspace, "session-1");

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdMembershipService CreateService()
    {
        var handler = new EtcdScriptedHandler();

        return CreateService(handler);
    }

    private EtcdMembershipService CreateService(EtcdScriptedHandler handler)
    {
        var server = EtcdScriptedServers.Create(Scope, handler);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var polling = EtcdTestScope.CreatePolling();

        return new EtcdMembershipService(server, keys, conflicts, polling);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var polling = EtcdTestScope.CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(null!, keys, conflicts, polling)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var conflicts = EtcdTestScope.CreateConflicts();
        var polling = EtcdTestScope.CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, null!, conflicts, polling)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();
        var polling = EtcdTestScope.CreatePolling();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, keys, null!, polling)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPolling_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();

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
        var handler = new EtcdScriptedHandler();
        var service = CreateService(handler);
        var group = Keyspace.CreateKey("group");
        var member = new Member(Unissued, "a", "10.0.0.4:5000");

        var status = await service.JoinAsync(
            group,
            member,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.SessionEnded, status);
        Assert.Empty(handler.Uris);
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
        var handler = new EtcdScriptedHandler();
        var service = CreateService(handler);
        var group = Keyspace.CreateKey("group");

        await service.LeaveAsync(group, Unissued, null, TestContext.Current.CancellationToken);

        Assert.Empty(handler.Uris);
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
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var time = new EtcdSteppedTime();
        var polling = new EtcdPolling(time);
        var service = new EtcdMembershipService(server, keys, conflicts, polling);
        var group = Keyspace.CreateKey("group");

        await using var views = service
            .WatchAsync(group, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        var started = await views.MoveNextAsync();
        var moving = views.MoveNextAsync().AsTask();
        await time.StepAsync(EtcdPolling.Interval, cancellationToken);
        await time.StepAsync(EtcdPolling.Interval, cancellationToken);
        var changed = await moving;

        Assert.True(started);
        Assert.True(changed);
        var member = Assert.Single(views.Current.Members);
        Assert.Equal("10.0.0.5:5000", member.Address);
    }

    #endregion
}
