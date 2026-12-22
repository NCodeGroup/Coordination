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
    private const string MemberPath = "ncode-coordination/prod/tcell/_s/tset/_/tm1/";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("set");

    private static KeySegment Member { get; } = KeySegment.FromString("m1");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer StoredMember(DateTimeOffset deadline)
    {
        var value = ConsulStates.WriteMember(Key, Member);
        var flags = (ulong)deadline.ToUnixTimeMilliseconds();
        var entry = new ConsulKvEntry
        {
            Key = MemberPath,
            Value = value,
            Flags = flags,
            ModifyIndex = 7,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulTxnOperation[] OperationsOf(ConsulScriptedRequest request)
    {
        var info = ConsulJsonContext.Default.ConsulTxnOperationArray;
        var operations = JsonSerializer.Deserialize(request.Body, info);

        return operations
            ?? throw new InvalidOperationException("The request holds no operations.");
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
    public async Task AddAsync_CountChangedBeforeTheWrite_AddsTheMemberOnTheNextAttempt()
    {
        var changed = ConsulScriptedAnswer.RolledBack(1);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            changed,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var added = await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(added);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task AddAsync_MemberDeletedBetweenTheCheckAndTheRead_AddsTheMemberOnTheNextAttempt()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            existed,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        var added = await service.AddAsync(
            Key,
            Member,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.True(added);
        Assert.Equal(5, handler.Requests.Count);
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
        var operations = OperationsOf(requests[2]);
        var written = operations[2].Kv;
        Assert.NotNull(written);
        var state = ConsulStates.Read(written.Value);
        Assert.Equal(0, state.Count);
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

    #endregion
}
