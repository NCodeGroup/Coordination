// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Membership.Tests;

public sealed class ConsulMembershipServiceTests : IDisposable
{
    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string OtherSessionText = "1a5b9365-3088-a869-c00d-e43ed5a0143e";

    private const string MembersRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_g/tgroup/_/?recurse&consistent";

    private const string MarkerPath =
        "ncode-coordination/prod/ttcell/_a/0ddbea7d-4e4a-8513-5874-b4f82890d678/";

    private const string NodeId = "n1";

    private const string OtherNodeId = "n2";

    private const string Address = "10.0.0.4:5000";

    private const string OtherAddress = "10.0.0.5:5001";

    private const string MetadataName = "conformance.zone";

    private const string OtherMetadataName = "conformance.rack";

    private const string MetadataValue = "a";

    private const string OtherMetadataValue = "b";

    private const ulong StoredIndex = 7;

    private const ulong NextIndex = 9;

    private const ulong LaterIndex = 11;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "other");

    private static CoordinationKey Group { get; } = Keyspace.CreateKey("group");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ConsulKeys Keys { get; } = new(ConsulTestScope.KeyPrefix);

    private static SessionId Session { get; } = new(Keyspace, SessionText);

    private static SessionId OtherSession { get; } = new(Keyspace, OtherSessionText);

    private static Member Node { get; } = new(Session, NodeId, Address);

    private static Member OtherNode { get; } = new(OtherSession, OtherNodeId, Address);

    private static Revision StoredRevision { get; } = new((long)StoredIndex);

    private static Revision NextRevision { get; } = new((long)NextIndex);

    private static byte[] Foreign { get; } = "{}"u8.ToArray();

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static string PathOf(string nodeId)
    {
        var segment = KeySegment.FromString(nodeId);

        return Keys.ForMember(Group, ConsulKeys.Groups, segment);
    }

    private static ConsulKvEntry EntryOf(Member member, ulong index)
    {
        var path = PathOf(member.NodeId);
        var value = ConsulStates.WriteGroupMember(Group, member);

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Session = member.Session.Value,
            ModifyIndex = index,
        };
    }

    private static ConsulScriptedAnswer GroupAt(ulong index, params Member[] members)
    {
        var entries = new ConsulKvEntry[members.Length];
        for (var position = 0; position < members.Length; position++)
        {
            entries[position] = EntryOf(members[position], index);
        }

        if (entries.Length == 0)
        {
            return ConsulScriptedAnswer.NotFound with { Index = index };
        }

        return ConsulScriptedAnswer.Stored(entries) with
        {
            Index = index,
        };
    }

    private static Member WithMetadata(string name)
    {
        var metadata = ImmutableDictionary<string, string>.Empty.Add(name, MetadataValue);

        return new Member(Session, NodeId, Address) { Metadata = metadata };
    }

    private ConsulMembershipService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        return new ConsulMembershipService(store, watches);
    }

    private IAsyncEnumerator<MembershipView> Watch(
        ConsulScriptedHandler handler,
        CancellationToken cancellationToken
    )
    {
        var service = CreateService(handler);

        return service
            .WatchAsync(Group, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
    }

    private async ValueTask<MembershipView> SecondViewAsync(
        ConsulScriptedHandler handler,
        CancellationToken cancellationToken
    )
    {
        await using var stream = Watch(handler, cancellationToken);
        await ConsulStreams.NextAsync(stream, cancellationToken);

        return await ConsulStreams.NextAsync(stream, cancellationToken);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulMembershipService(null!, watches)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulMembershipService(store, null!)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    #endregion

    #region JoinAsync Tests

    [Fact]
    public async Task JoinAsync_NullGroup_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.JoinAsync(null!, Node, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public async Task JoinAsync_NullMember_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.JoinAsync(Group, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("member", exception.ParamName);
    }

    [Fact]
    public async Task JoinAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .JoinAsync(Group, Node, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task JoinAsync_SessionTheProviderNeverIssued_ReturnsSessionEndedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var session = new SessionId(OtherKeyspace, SessionText);
        var member = new Member(session, NodeId, Address);

        var status = await service.JoinAsync(
            Group,
            member,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.SessionEnded, status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task JoinAsync_EmptyGroup_ReadsTheMembersConsistentlyFirst()
    {
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        Assert.Equal(MembersRoute, handler.Requests[0].Target);
    }

    [Fact]
    public async Task JoinAsync_EmptyGroup_ChecksTheSessionsMarkerFirst()
    {
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckSession, operations[0].Verb);
        Assert.Equal(MarkerPath, operations[0].Key);
        Assert.Equal(SessionText, operations[0].Session);
    }

    [Fact]
    public async Task JoinAsync_EmptyGroup_ChecksThatTheMembersKeyIsAbsent()
    {
        var path = PathOf(NodeId);
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[1].Verb);
        Assert.Equal(path, operations[1].Key);
    }

    [Fact]
    public async Task JoinAsync_EmptyGroup_LocksTheMembersKeyWithTheSession()
    {
        var path = PathOf(NodeId);
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[2].Verb);
        Assert.Equal(path, operations[2].Key);
        Assert.Equal(SessionText, operations[2].Session);
    }

    [Fact]
    public async Task JoinAsync_EmptyGroup_WritesTheMembersValueInTheLock()
    {
        var expected = ConsulStates.WriteGroupMember(Group, Node);
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(expected, operations[2].Value);
    }

    [Fact]
    public async Task JoinAsync_EmptyGroup_ReturnsJoined()
    {
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var status = await service.JoinAsync(
            Group,
            Node,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.Joined, status);
    }

    [Fact]
    public async Task JoinAsync_NodeIdHeldByAnotherSession_ReturnsNodeIdTakenWithoutATransaction()
    {
        var holder = new Member(OtherSession, NodeId, Address);
        var held = GroupAt(StoredIndex, holder);
        var handler = new ConsulScriptedHandler(held);
        var service = CreateService(handler);

        var status = await service.JoinAsync(
            Group,
            Node,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.NodeIdTaken, status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task JoinAsync_SessionJoinsAgain_ChecksTheIndexOfItsKey()
    {
        var path = PathOf(NodeId);
        var joined = GroupAt(StoredIndex, Node);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[1].Verb);
        Assert.Equal(path, operations[1].Key);
        Assert.Equal(StoredIndex, operations[1].Index);
    }

    [Fact]
    public async Task JoinAsync_SessionJoinsAgain_LocksItsKeyLast()
    {
        var path = PathOf(NodeId);
        var joined = GroupAt(StoredIndex, Node);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(3, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[2].Verb);
        Assert.Equal(path, operations[2].Key);
    }

    [Fact]
    public async Task JoinAsync_SessionUnderAnotherNodeId_ChecksTheIndexOfThatEntry()
    {
        var other = PathOf(OtherNodeId);
        var before = new Member(Session, OtherNodeId, Address);
        var joined = GroupAt(StoredIndex, before);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[1].Verb);
        Assert.Equal(other, operations[1].Key);
        Assert.Equal(StoredIndex, operations[1].Index);
    }

    [Fact]
    public async Task JoinAsync_SessionUnderAnotherNodeId_DeletesThatEntry()
    {
        var other = PathOf(OtherNodeId);
        var before = new Member(Session, OtherNodeId, Address);
        var joined = GroupAt(StoredIndex, before);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[3].Verb);
        Assert.Equal(other, operations[3].Key);
    }

    [Fact]
    public async Task JoinAsync_SessionUnderAnotherNodeId_LocksTheNewKeyWhileItIsAbsent()
    {
        var before = new Member(Session, OtherNodeId, Address);
        var joined = GroupAt(StoredIndex, before);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(5, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[2].Verb);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[4].Verb);
    }

    [Fact]
    public async Task JoinAsync_AnotherSessionUnderAnotherNodeId_LeavesItsEntryAlone()
    {
        var joined = GroupAt(StoredIndex, OtherNode);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(3, operations.Length);
    }

    [Fact]
    public async Task JoinAsync_SessionCheckFails_ReturnsSessionEnded()
    {
        var empty = GroupAt(StoredIndex);
        var failed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(empty, failed);
        var service = CreateService(handler);

        var status = await service.JoinAsync(
            Group,
            Node,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.SessionEnded, status);
    }

    [Fact]
    public async Task JoinAsync_LockRefused_ReturnsNodeIdTaken()
    {
        var empty = GroupAt(StoredIndex);
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(empty, refused, ConsulScriptedAnswer.NotFound);
        var service = CreateService(handler);

        var status = await service.JoinAsync(
            Group,
            Node,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.NodeIdTaken, status);
    }

    [Fact]
    public async Task JoinAsync_KeyChangedBeforeTheWrite_ReadsTheGroupAgainAndJoins()
    {
        var empty = GroupAt(StoredIndex);
        var changed = ConsulScriptedAnswer.RolledBack(1);
        var again = GroupAt(NextIndex);
        var handler = new ConsulScriptedHandler(
            empty,
            changed,
            again,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var status = await service.JoinAsync(
            Group,
            Node,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(MembershipJoinStatus.Joined, status);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task JoinAsync_MemberKeyNotHeldByASession_ThrowsUnavailableWithoutATransaction()
    {
        var entry = new ConsulKvEntry { Key = PathOf(OtherNodeId), ModifyIndex = StoredIndex };
        var stored = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.JoinAsync(Group, Node, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Single(handler.Requests);
    }

    #endregion

    #region LeaveAsync Tests

    [Fact]
    public async Task LeaveAsync_NullGroup_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.LeaveAsync(null!, Session, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public async Task LeaveAsync_NullSession_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.LeaveAsync(Group, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("session", exception.ParamName);
    }

    [Fact]
    public async Task LeaveAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .LeaveAsync(Group, Session, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task LeaveAsync_SessionTheProviderNeverIssued_ReturnsWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var session = new SessionId(OtherKeyspace, SessionText);

        await service.LeaveAsync(Group, session, null, TestContext.Current.CancellationToken);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task LeaveAsync_SessionNotAMember_ReadsTheGroupAndSendsNoTransaction()
    {
        var joined = GroupAt(StoredIndex, OtherNode);
        var handler = new ConsulScriptedHandler(joined);
        var service = CreateService(handler);

        await service.LeaveAsync(Group, Session, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(MembersRoute, request.Target);
    }

    [Fact]
    public async Task LeaveAsync_SessionIsAMember_ChecksTheIndexOfItsEntryFirst()
    {
        var path = PathOf(NodeId);
        var joined = GroupAt(StoredIndex, Node, OtherNode);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.LeaveAsync(Group, Session, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(path, operations[0].Key);
        Assert.Equal(StoredIndex, operations[0].Index);
    }

    [Fact]
    public async Task LeaveAsync_SessionIsAMember_DeletesOnlyItsEntry()
    {
        var path = PathOf(NodeId);
        var joined = GroupAt(StoredIndex, Node, OtherNode);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.LeaveAsync(Group, Session, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Verb);
        Assert.Equal(path, operations[1].Key);
    }

    [Fact]
    public async Task LeaveAsync_EntryChangedBeforeTheDelete_ReadsTheGroupAgain()
    {
        var joined = GroupAt(StoredIndex, Node);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var left = GroupAt(NextIndex);
        var handler = new ConsulScriptedHandler(joined, changed, left);
        var service = CreateService(handler);

        await service.LeaveAsync(Group, Session, null, TestContext.Current.CancellationToken);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(MembersRoute, handler.Requests[2].Target);
    }

    [Fact]
    public async Task LeaveAsync_MemberKeyNotHeldByASession_ThrowsUnavailableWithoutATransaction()
    {
        var entry = new ConsulKvEntry { Key = PathOf(NodeId), ModifyIndex = StoredIndex };
        var stored = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.LeaveAsync(Group, Session, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Single(handler.Requests);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_NullGroup_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReadAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public async Task ReadAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.ReadAsync(Group, WithExtension, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadAsync_Group_ReadsItsMembersConsistently()
    {
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty);
        var service = CreateService(handler);

        await service.ReadAsync(Group, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(MembersRoute, request.Target);
    }

    [Fact]
    public async Task ReadAsync_EmptyGroup_ReturnsNoMemberAtTheReadsIndex()
    {
        var empty = GroupAt(StoredIndex);
        var handler = new ConsulScriptedHandler(empty);
        var service = CreateService(handler);

        var view = await service.ReadAsync(Group, null, TestContext.Current.CancellationToken);

        Assert.Equal(Group, view.Group);
        Assert.Empty(view.Members);
        Assert.Equal(StoredRevision, view.Revision);
    }

    [Fact]
    public async Task ReadAsync_Member_ReturnsItsNodeIdAddressAndSession()
    {
        var joined = GroupAt(StoredIndex, Node);
        var handler = new ConsulScriptedHandler(joined);
        var service = CreateService(handler);

        var view = await service.ReadAsync(Group, null, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Equal(NodeId, member.NodeId);
        Assert.Equal(Address, member.Address);
        Assert.Equal(Session, member.Session);
    }

    [Fact]
    public async Task ReadAsync_MemberWrittenAfterTheReadsIndex_ReturnsTheMembersIndexAsTheRevision()
    {
        var entry = EntryOf(Node, NextIndex);
        var stored = ConsulScriptedAnswer.Stored(entry) with { Index = StoredIndex };
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var view = await service.ReadAsync(Group, null, TestContext.Current.CancellationToken);

        Assert.Equal(NextRevision, view.Revision);
    }

    [Fact]
    public async Task ReadAsync_MemberValueTheProviderDidNotWrite_ThrowsUnavailable()
    {
        var entry = new ConsulKvEntry
        {
            Key = PathOf(NodeId),
            Value = Foreign,
            Session = SessionText,
            ModifyIndex = StoredIndex,
        };
        var stored = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.ReadAsync(Group, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion

    #region WatchAsync Tests

    [Fact]
    public void WatchAsync_NullGroup_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("group", exception.ParamName);
    }

    [Fact]
    public void WatchAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<CoordinationException>(() =>
            service.WatchAsync(Group, WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task WatchAsync_Started_ReadsTheGroupConsistently()
    {
        var joined = GroupAt(StoredIndex, Node);
        var handler = new ConsulScriptedHandler(joined);
        await using var stream = Watch(handler, TestContext.Current.CancellationToken);

        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(MembersRoute, request.Target);
    }

    [Fact]
    public async Task WatchAsync_Started_YieldsTheCurrentViewFirst()
    {
        var joined = GroupAt(StoredIndex, Node);
        var handler = new ConsulScriptedHandler(joined);
        await using var stream = Watch(handler, TestContext.Current.CancellationToken);

        var first = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var member = Assert.Single(first.Members);
        Assert.Equal(NodeId, member.NodeId);
        Assert.Equal(StoredRevision, first.Revision);
    }

    [Fact]
    public async Task WatchAsync_MemberJoins_YieldsAViewWithItAtTheAnswersRevision()
    {
        var joined = GroupAt(StoredIndex, Node);
        var grown = GroupAt(NextIndex, Node, OtherNode);
        var handler = new ConsulScriptedHandler(joined, grown);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        Assert.Equal(2, view.Members.Length);
        Assert.Equal(NextRevision, view.Revision);
    }

    [Fact]
    public async Task WatchAsync_MemberLeaves_YieldsAViewWithoutIt()
    {
        var joined = GroupAt(StoredIndex, Node, OtherNode);
        var shrunk = GroupAt(NextIndex, OtherNode);
        var handler = new ConsulScriptedHandler(joined, shrunk);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Equal(OtherNodeId, member.NodeId);
    }

    [Fact]
    public async Task WatchAsync_AnotherSessionTakesTheNodeId_YieldsTheNewView()
    {
        var joined = GroupAt(StoredIndex, Node);
        var replacement = new Member(OtherSession, NodeId, Address);
        var taken = GroupAt(NextIndex, replacement);
        var handler = new ConsulScriptedHandler(joined, taken);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Equal(OtherSession, member.Session);
    }

    [Fact]
    public async Task WatchAsync_SessionJoinsUnderAnotherNodeId_YieldsTheNewView()
    {
        var joined = GroupAt(StoredIndex, Node);
        var renamed = new Member(Session, OtherNodeId, Address);
        var moved = GroupAt(NextIndex, renamed);
        var handler = new ConsulScriptedHandler(joined, moved);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Equal(OtherNodeId, member.NodeId);
    }

    [Fact]
    public async Task WatchAsync_MemberChangesItsAddress_YieldsTheNewView()
    {
        var joined = GroupAt(StoredIndex, Node);
        var readdressed = new Member(Session, NodeId, OtherAddress);
        var changed = GroupAt(NextIndex, readdressed);
        var handler = new ConsulScriptedHandler(joined, changed);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Equal(OtherAddress, member.Address);
    }

    [Fact]
    public async Task WatchAsync_MemberGainsMetadata_YieldsTheNewView()
    {
        var joined = GroupAt(StoredIndex, Node);
        var tagged = WithMetadata(MetadataName);
        var changed = GroupAt(NextIndex, tagged);
        var handler = new ConsulScriptedHandler(joined, changed);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Single(member.Metadata);
    }

    [Fact]
    public async Task WatchAsync_MemberRenamesItsMetadata_YieldsTheNewView()
    {
        var before = WithMetadata(MetadataName);
        var joined = GroupAt(StoredIndex, before);
        var after = WithMetadata(OtherMetadataName);
        var changed = GroupAt(NextIndex, after);
        var handler = new ConsulScriptedHandler(joined, changed);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        var renamed = member.Metadata.ContainsKey(OtherMetadataName);
        Assert.True(renamed);
    }

    [Fact]
    public async Task WatchAsync_MemberChangesAMetadataValue_YieldsTheNewView()
    {
        var before = WithMetadata(MetadataName);
        var joined = GroupAt(StoredIndex, before);
        var metadata = ImmutableDictionary<string, string>.Empty.Add(
            MetadataName,
            OtherMetadataValue
        );
        var after = new Member(Session, NodeId, Address) { Metadata = metadata };
        var changed = GroupAt(NextIndex, after);
        var handler = new ConsulScriptedHandler(joined, changed);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        var member = Assert.Single(view.Members);
        Assert.Equal(OtherMetadataValue, member.Metadata[MetadataName]);
    }

    [Fact]
    public async Task WatchAsync_TokenCanceledWhileTheNextReadWaits_EndsWithACancellation()
    {
        var joined = GroupAt(StoredIndex, Node);
        var handler = new ConsulScriptedHandler(joined, ConsulScriptedAnswer.Unanswered);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        await using var stream = Watch(handler, source.Token);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        var next = ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public async Task WatchAsync_AnswerWithTheSameMembers_YieldsNothingForIt()
    {
        var joined = GroupAt(StoredIndex, Node);
        var same = GroupAt(NextIndex, Node);
        var grown = GroupAt(LaterIndex, Node, OtherNode);
        var handler = new ConsulScriptedHandler(joined, same, grown);

        var view = await SecondViewAsync(handler, TestContext.Current.CancellationToken);

        Assert.Equal(2, view.Members.Length);
    }

    #endregion
}
