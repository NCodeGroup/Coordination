// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Sets.Tests;

public sealed class ConsulSetServiceTests : IDisposable
{
    private const string MemberPath = "ncode-coordination/prod/ttcell/_s/tset/_/tm1/";

    private const string ExpiredMemberPath = "ncode-coordination/prod/ttcell/_s/tset/_/tm2/";

    private const string OtherMemberPath = "ncode-coordination/prod/ttcell/_s/tset/_/tm3/";

    private const string CountPath = "ncode-coordination/prod/ttcell/_s/tset/";

    private const string MembersPath = "ncode-coordination/prod/ttcell/_s/tset/_/";

    private const ulong MemberIndex = 7;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("set");

    private static KeySegment Member { get; } = KeySegment.FromString("m1");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulKvEntry MemberEntry(
        string path,
        KeySegment member,
        DateTimeOffset deadline
    )
    {
        var value = ConsulStates.WriteMember(Key, member);
        var flags = (ulong)deadline.ToUnixTimeMilliseconds();

        return new ConsulKvEntry
        {
            Key = path,
            Value = value,
            Flags = flags,
            ModifyIndex = MemberIndex,
        };
    }

    private static ConsulScriptedAnswer StoredMember(DateTimeOffset deadline)
    {
        var entry = MemberEntry(MemberPath, Member, deadline);

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulScriptedAnswer StoredCount(long count)
    {
        var value = ConsulStates.WriteCount(Key, count);
        var entry = new ConsulKvEntry
        {
            Key = CountPath,
            Value = value,
            ModifyIndex = 9,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulScriptedAnswer FoundMembers(ConsulKvEntry[] entries)
    {
        var body = JsonSerializer.Serialize(entries, ConsulJsonContext.Default.ConsulKvEntryArray);

        return ConsulScriptedAnswer.Ok(body);
    }

    // The count read, a transaction that finds the member present, the read of the member and the applied retry.
    private static ConsulScriptedHandler CreateExpiredMemberHandler()
    {
        var past = Start.AddSeconds(-1);
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var stored = StoredMember(past);

        return new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            existed,
            stored,
            ConsulScriptedAnswer.Applied
        );
    }

    // The count read, a transaction whose count check fails, the count read again and the applied retry.
    private static ConsulScriptedHandler CreateCountChangedHandler()
    {
        var changed = ConsulScriptedAnswer.RolledBack(1);

        return new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            changed,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
    }

    // The count read, a transaction that finds the member present, the read of the member that finds it gone, the
    // count read again and the applied retry.
    private static ConsulScriptedHandler CreateMemberDeletedHandler()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);

        return new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            existed,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
    }

    // The count read at the largest count, the read of the members and the applied transaction.
    private static ConsulScriptedHandler CreateFullSetHandler()
    {
        var past = Start.AddSeconds(-1);
        var expiredMember = KeySegment.FromString("m2");
        var expiredEntry = MemberEntry(ExpiredMemberPath, expiredMember, past);
        ConsulKvEntry[] entries = [expiredEntry];
        var full = StoredCount(CoordinationLimits.MaxSetMembers);
        var members = FoundMembers(entries);

        return new ConsulScriptedHandler(full, members, ConsulScriptedAnswer.Applied);
    }

    private ConsulSetService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        return new ConsulSetService(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulSetService(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region FullMessage Property Tests

    [Fact]
    public void FullMessage_Always_NamesTheLargestSet()
    {
        const string expected = "A set holds at most 10,000 live members.";

        var message = ConsulSetService.FullMessage;

        Assert.Equal(expected, message);
    }

    #endregion

    #region AddAsync Tests

    [Fact]
    public async Task AddAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .AddAsync(null!, Member, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_NullMember_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .AddAsync(Key, null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("member", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_NullTimeToLive_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .AddAsync(Key, Member, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task AddAsync_CountChangedBeforeTheWrite_ReturnsTrue()
    {
        var handler = CreateCountChangedHandler();
        var service = CreateService(handler);

        var added = await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(added);
    }

    [Fact]
    public async Task AddAsync_CountChangedBeforeTheWrite_ReadsAndSendsAgain()
    {
        var handler = CreateCountChangedHandler();
        var service = CreateService(handler);

        await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task AddAsync_MemberDeletedBetweenTheCheckAndTheRead_ReturnsTrue()
    {
        var handler = CreateMemberDeletedHandler();
        var service = CreateService(handler);

        var added = await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(added);
    }

    [Fact]
    public async Task AddAsync_MemberDeletedBetweenTheCheckAndTheRead_ReadsAndSendsAgain()
    {
        var handler = CreateMemberDeletedHandler();
        var service = CreateService(handler);

        await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(5, handler.Requests.Count);
    }

    [Fact]
    public async Task AddAsync_FullSetOfLiveMembers_ThrowsLimitExceededNotAppliedWithTheFullMessage()
    {
        var live = Start.AddHours(1);
        var otherMember = KeySegment.FromString("m3");
        var otherEntry = MemberEntry(OtherMemberPath, otherMember, live);
        ConsulKvEntry[] entries = [otherEntry];
        var full = StoredCount(CoordinationLimits.MaxSetMembers);
        var members = FoundMembers(entries);
        var handler = new ConsulScriptedHandler(full, members);
        var service = CreateService(handler);
        const string expected = "A set holds at most 10,000 live members.";

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .AddAsync(Key, Member, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task AddAsync_MemberPastItsDeadline_ReturnsTrue()
    {
        var handler = CreateExpiredMemberHandler();
        var service = CreateService(handler);

        var added = await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(added);
    }

    [Fact]
    public async Task AddAsync_MemberPastItsDeadline_ChecksItsIndexBeforeTheWrite()
    {
        var handler = CreateExpiredMemberHandler();
        var service = CreateService(handler);

        await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = ConsulScriptedRequest.OperationsOf(handler.Requests[3].Body);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Kv?.Verb);
        Assert.Equal(MemberPath, operations[0].Kv?.Key);
        Assert.Equal<ulong?>(MemberIndex, operations[0].Kv?.Index);
    }

    [Fact]
    public async Task AddAsync_FullSetWithAMemberPastItsDeadline_ChecksItsIndexBeforeTheDelete()
    {
        var handler = CreateFullSetHandler();
        var service = CreateService(handler);

        await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = ConsulScriptedRequest.OperationsOf(handler.Requests[2].Body);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Kv?.Verb);
        Assert.Equal(ExpiredMemberPath, operations[0].Kv?.Key);
        Assert.Equal<ulong?>(MemberIndex, operations[0].Kv?.Index);
    }

    [Fact]
    public async Task AddAsync_FullSetWithAMemberPastItsDeadline_DeletesItAfterTheChecks()
    {
        var handler = CreateFullSetHandler();
        var service = CreateService(handler);

        await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = ConsulScriptedRequest.OperationsOf(handler.Requests[2].Body);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[3].Kv?.Verb);
        Assert.Equal(ExpiredMemberPath, operations[3].Kv?.Key);
    }

    #endregion

    #region RemoveAsync Tests

    [Fact]
    public async Task RemoveAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.RemoveAsync(null!, Member, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task RemoveAsync_NullMember_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.RemoveAsync(Key, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("member", exception.ParamName);
    }

    [Fact]
    public async Task RemoveAsync_MemberPastItsDeadline_ReturnsFalse()
    {
        var past = Start.AddSeconds(-1);
        var stored = StoredMember(past);
        var handler = new ConsulScriptedHandler(
            stored,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var removed = await service.RemoveAsync(
            Key,
            Member,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(removed);
    }

    [Fact]
    public async Task RemoveAsync_SetWithoutACount_WritesACountOfZero()
    {
        var live = Start.AddHours(1);
        var stored = StoredMember(live);
        var handler = new ConsulScriptedHandler(
            stored,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.RemoveAsync(Key, Member, null, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        var operations = ConsulScriptedRequest.OperationsOf(requests[2].Body);
        var written = operations[3].Kv;
        Assert.NotNull(written);
        var state = ConsulStates.Read(written.Value);
        Assert.Equal(0, state.Count);
    }

    [Fact]
    public async Task RemoveAsync_LiveMember_ChecksItsIndexBeforeTheDelete()
    {
        var live = Start.AddHours(1);
        var stored = StoredMember(live);
        var handler = new ConsulScriptedHandler(
            stored,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.RemoveAsync(Key, Member, null, TestContext.Current.CancellationToken);

        var operations = ConsulScriptedRequest.OperationsOf(handler.Requests[2].Body);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Kv?.Verb);
        Assert.Equal(MemberPath, operations[0].Kv?.Key);
        Assert.Equal<ulong?>(MemberIndex, operations[0].Kv?.Index);
    }

    [Fact]
    public async Task RemoveAsync_LiveMember_DeletesItAfterTheChecks()
    {
        var live = Start.AddHours(1);
        var stored = StoredMember(live);
        var handler = new ConsulScriptedHandler(
            stored,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.RemoveAsync(Key, Member, null, TestContext.Current.CancellationToken);

        var operations = ConsulScriptedRequest.OperationsOf(handler.Requests[2].Body);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[2].Kv?.Verb);
        Assert.Equal(MemberPath, operations[2].Kv?.Key);
    }

    #endregion

    #region ListAsync Tests

    [Fact]
    public async Task ListAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ListAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task ListAsync_LiveAndExpiredMember_ListsTheLiveMember()
    {
        var live = Start.AddHours(1);
        var past = Start.AddSeconds(-1);
        var expiredMember = KeySegment.FromString("m2");
        var liveEntry = MemberEntry(MemberPath, Member, live);
        var expiredEntry = MemberEntry(ExpiredMemberPath, expiredMember, past);
        ConsulKvEntry[] entries = [liveEntry, expiredEntry];
        var body = JsonSerializer.Serialize(entries, ConsulJsonContext.Default.ConsulKvEntryArray);
        var found = ConsulScriptedAnswer.Ok(body);
        var handler = new ConsulScriptedHandler(found);
        var service = CreateService(handler);
        KeySegment[] expected = [Member];

        var members = await service.ListAsync(Key, null, TestContext.Current.CancellationToken);

        Assert.Equal<KeySegment>(expected, members);
    }

    #endregion

    #region ClearAsync Tests

    [Fact]
    public async Task ClearAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ClearAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task ClearAsync_Key_SendsTheTreeDeleteOfItsMembersThenTheDeleteOfItsCount()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.ClearAsync(Key, null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        var operations = ConsulScriptedRequest.OperationsOf(request.Body);
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.DeleteTree, operations[0].Kv?.Verb);
        Assert.Equal(MembersPath, operations[0].Kv?.Key);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Kv?.Verb);
        Assert.Equal(CountPath, operations[1].Kv?.Key);
    }

    #endregion
}
