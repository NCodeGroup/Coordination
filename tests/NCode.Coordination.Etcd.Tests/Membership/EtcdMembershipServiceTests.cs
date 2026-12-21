// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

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
        var watches = EtcdTestScope.CreateWatches(server);

        return new EtcdMembershipService(server, keys, conflicts, watches);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var other = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(other);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(null!, keys, conflicts, watches)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var conflicts = EtcdTestScope.CreateConflicts();
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, null!, conflicts, watches)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, keys, null!, watches)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdMembershipService(server, keys, conflicts, null!)
        );

        Assert.Equal("watches", exception.ParamName);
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
    public async Task WatchAsync_AChangeThatKeepsTheMembers_YieldsNoView()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = Convert.ToBase64String("""{"v":1,"node":"a","address":"10.0.0.4:5000"}"""u8);
        var moved = Convert.ToBase64String("""{"v":1,"node":"a","address":"10.0.0.5:5000"}"""u8);
        var watch =
            """{"result":{"header":{"revision":"8"},"created":true}}"""
            + "\n"
            + $$$"""{"result":{"header":{"revision":"9"},"events":[{"kv":{"key":"YQ==","value":"{{{first}}}","create_revision":"8","mod_revision":"9","version":"2","lease":"171"}}]}}"""
            + "\n"
            + $$$"""{"result":{"header":{"revision":"10"},"events":[{"kv":{"key":"YQ==","value":"{{{moved}}}","create_revision":"8","mod_revision":"10","version":"3","lease":"171"}}]}}"""
            + "\n";
        var server = EtcdScriptedServers.Create(
            Scope,
            $$"""{"header":{"revision":"8"},"kvs":[{"key":"YQ==","value":"{{first}}","create_revision":"8","mod_revision":"8","version":"1","lease":"171"}],"count":"1"}""",
            watch
        );
        var keys = EtcdTestScope.CreateKeys();
        var conflicts = EtcdTestScope.CreateConflicts();
        var watches = EtcdTestScope.CreateWatches(server);
        var service = new EtcdMembershipService(server, keys, conflicts, watches);
        var group = Keyspace.CreateKey("group");

        await using var views = service
            .WatchAsync(group, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        var started = await views.MoveNextAsync();
        var changed = await views.MoveNextAsync();

        Assert.True(started);
        Assert.True(changed);
        Assert.Equal(10, views.Current.Revision.Value);
        var member = Assert.Single(views.Current.Members);
        Assert.Equal("10.0.0.5:5000", member.Address);
    }

    #endregion
}
