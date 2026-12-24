// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Notifications.Tests;

public sealed class ConsulNotificationServiceTests : IDisposable
{
    private const string TopicPath = "ncode-coordination/prod/ttcell/_n/ttopic/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_n/ttopic/?consistent";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_n/ttopic/?index=7&wait=50000ms";

    private const string PayloadTooLongMessage = "A payload has at most 4,096 bytes.";

    private const ulong LowerIndex = 5;

    private const ulong StoredIndex = 7;

    private const ulong NextIndex = 9;

    private const ulong LaterIndex = 11;

    private const long FirstNumber = 1;

    private const long StoredCount = 2;

    private const long NextCount = 3;

    private const long FarCount = 5;

    private const int Kept = 16;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Topic { get; } = Keyspace.CreateKey("topic");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static byte[] Payload { get; } = "m"u8.ToArray();

    private static byte[] First { get; } = "m1"u8.ToArray();

    private static byte[] Second { get; } = "m2"u8.ToArray();

    private static byte[] Third { get; } = "m3"u8.ToArray();

    private static byte[] Fourth { get; } = "m4"u8.ToArray();

    private static byte[] Foreign { get; } = "{}"u8.ToArray();

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulKvEntry Entry(ulong index, long count, byte[][] messages)
    {
        var value = ConsulStates.WriteTopic(Topic, count, messages);

        return new ConsulKvEntry
        {
            Key = TopicPath,
            Value = value,
            ModifyIndex = index,
        };
    }

    private static ConsulScriptedAnswer TopicAt(ulong index, long count, params byte[][] messages)
    {
        var entry = Entry(index, count, messages);

        return ConsulScriptedAnswer.Stored(entry) with
        {
            Index = index,
        };
    }

    private static ConsulScriptedAnswer Stored() =>
        TopicAt(StoredIndex, StoredCount, First, Second);

    private static ConsulScriptedAnswer Published() =>
        TopicAt(NextIndex, NextCount, First, Second, Third);

    private ConsulNotificationService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        var tallies = ConsulScriptedServers.CreateTopicTallies(store);

        return new ConsulNotificationService(store, watches, tallies);
    }

    private IAsyncEnumerator<Notification> Subscribe(ConsulScriptedHandler handler)
    {
        var service = CreateService(handler);

        return service
            .SubscribeAsync(Topic, null, TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
    }

    private async ValueTask<(
        ArgumentException Exception,
        ConsulScriptedHandler Handler
    )> PublishOneByteOverTheLimitAsync(CancellationToken cancellationToken)
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var payload = new byte[CoordinationLimits.MaxPayloadLength + 1];

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.PublishAsync(Topic, payload, null, cancellationToken).AsTask()
        );

        return (exception, handler);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var watches = ConsulScriptedServers.CreateWatches(store);
        var tallies = ConsulScriptedServers.CreateTopicTallies(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulNotificationService(null!, watches, tallies)
        );

        Assert.Equal("store", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var tallies = ConsulScriptedServers.CreateTopicTallies(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulNotificationService(store, null!, tallies)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullTallies_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var watches = ConsulScriptedServers.CreateWatches(store);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulNotificationService(store, watches, null!)
        );

        Assert.Equal("tallies", exception.ParamName);
    }

    #endregion

    #region PayloadTooLongMessage Property Tests

    [Fact]
    public void PayloadTooLongMessage_Always_NamesTheLimit()
    {
        Assert.Equal(PayloadTooLongMessage, ConsulNotificationService.PayloadTooLongMessage);
    }

    #endregion

    #region PublishAsync Tests

    [Fact]
    public async Task PublishAsync_NullTopic_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .PublishAsync(null!, Payload, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("topic", exception.ParamName);
    }

    [Fact]
    public async Task PublishAsync_PayloadOneByteOverTheLimit_ThrowsForThePayload()
    {
        var (exception, _) = await PublishOneByteOverTheLimitAsync(
            TestContext.Current.CancellationToken
        );

        Assert.Equal("payload", exception.ParamName);
    }

    [Fact]
    public async Task PublishAsync_PayloadOneByteOverTheLimit_ThrowsThePayloadMessageWithoutARequest()
    {
        var (exception, handler) = await PublishOneByteOverTheLimitAsync(
            TestContext.Current.CancellationToken
        );

        Assert.StartsWith(PayloadTooLongMessage, exception.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PublishAsync_PayloadAtTheLimit_WritesTheTopic()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);
        var payload = new byte[CoordinationLimits.MaxPayloadLength];

        await service.PublishAsync(Topic, payload, null, TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task PublishAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .PublishAsync(Topic, Payload, WithExtension, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PublishAsync_AbsentTopic_ReadsItsKeyConsistentlyFirst()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken);

        Assert.Equal(ReadRoute, handler.Requests[0].Target);
    }

    [Fact]
    public async Task PublishAsync_AbsentTopic_ChecksThatTheKeyIsAbsent()
    {
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(TopicPath, operations[0].Key);
    }

    [Fact]
    public async Task PublishAsync_AbsentTopic_WritesTheFirstMessage()
    {
        var expected = ConsulStates.WriteTopic(Topic, FirstNumber, [Payload]);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[1].Verb);
        Assert.Equal(expected, operations[1].Value);
    }

    [Fact]
    public async Task PublishAsync_StoredTopic_WritesTheNextNumberWhileTheIndexIsUnchanged()
    {
        var expected = ConsulStates.WriteTopic(Topic, NextCount, [First, Second, Payload]);
        var stored = Stored();
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(StoredIndex, operations[0].Index);
        Assert.Equal(expected, operations[1].Value);
    }

    [Fact]
    public async Task PublishAsync_TopicThatKeepsSixteenMessages_DropsTheOldest()
    {
        var messages = new byte[Kept][];
        Array.Fill(messages, First);
        messages[1] = Second;
        var stored = TopicAt(StoredIndex, Kept, messages);
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        var entry = new ConsulKvEntry { Key = TopicPath, Value = operations[1].Value };
        var written = ConsulTopic.Read(entry);
        Assert.Equal(Kept + 1, written.Count);
        Assert.Equal(Kept, written.Messages.Length);
        Assert.Equal(Second, written.Messages[0]);
    }

    [Fact]
    public async Task PublishAsync_TopicChangedBeforeTheWrite_ReadsItAgainAndWrites()
    {
        var stored = Stored();
        var changed = Published();
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            stored,
            rolledBack,
            changed,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);

        await service.PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken);

        var operations = handler.Requests[3].KvOperations();
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal(NextIndex, operations[0].Index);
    }

    [Fact]
    public async Task PublishAsync_TopicTheProviderDidNotWrite_ThrowsUnavailableWithoutATransaction()
    {
        var entry = new ConsulKvEntry
        {
            Key = TopicPath,
            Value = Foreign,
            ModifyIndex = StoredIndex,
        };
        var stored = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(stored);
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .PublishAsync(Topic, Payload, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Single(handler.Requests);
    }

    #endregion

    #region SubscribeAsync Tests

    [Fact]
    public void SubscribeAsync_NullTopic_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.SubscribeAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("topic", exception.ParamName);
    }

    [Fact]
    public void SubscribeAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = Assert.Throws<CoordinationException>(() =>
            service.SubscribeAsync(Topic, WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SubscribeAsync_Started_ReadsTheTopicConsistently()
    {
        var stored = Stored();
        var handler = new ConsulScriptedHandler(stored);
        await using var stream = Subscribe(handler);

        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task SubscribeAsync_Started_YieldsAResyncOfZero()
    {
        var stored = Stored();
        var handler = new ConsulScriptedHandler(stored);
        await using var stream = Subscribe(handler);

        var first = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(first.IsResync);
        Assert.Equal(0, first.Sequence);
    }

    [Fact]
    public async Task SubscribeAsync_MessageAfterTheStart_DeliversItWithItsNumber()
    {
        var stored = Stored();
        var next = Published();
        var handler = new ConsulScriptedHandler(stored, next);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var message = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var payload = message.Payload.ToArray();
        Assert.False(message.IsResync);
        Assert.Equal(NextCount, message.Sequence);
        Assert.Equal(Third, payload);
    }

    [Fact]
    public async Task SubscribeAsync_TwoMessagesInOneAnswer_DeliversTheSecondAfterTheFirst()
    {
        var stored = Stored();
        var next = TopicAt(NextIndex, NextCount + 1, First, Second, Third, Fourth);
        var handler = new ConsulScriptedHandler(stored, next);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var message = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var payload = message.Payload.ToArray();
        Assert.Equal(NextCount + 1, message.Sequence);
        Assert.Equal(Fourth, payload);
    }

    [Fact]
    public async Task SubscribeAsync_FirstMessageOfAnAbsentTopic_DeliversNumberOne()
    {
        var absent = ConsulScriptedAnswer.NotFound with { Index = StoredIndex };
        var next = TopicAt(NextIndex, FirstNumber, First);
        var handler = new ConsulScriptedHandler(absent, next);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var message = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(FirstNumber, message.Sequence);
    }

    [Fact]
    public async Task SubscribeAsync_GapPastTheKeptMessages_ResyncsWithTheLastNumberDelivered()
    {
        var stored = Stored();
        var next = Published();
        var gap = TopicAt(LaterIndex, FarCount, Fourth);
        var handler = new ConsulScriptedHandler(stored, next, gap);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var resync = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(resync.IsResync);
        Assert.Equal(NextCount, resync.Sequence);
    }

    [Fact]
    public async Task SubscribeAsync_GapPastTheKeptMessages_GoesOnFromTheTopicsNumber()
    {
        var stored = Stored();
        var gap = TopicAt(NextIndex, FarCount, Fourth);
        var after = TopicAt(LaterIndex, FarCount + 1, Fourth, Payload);
        var handler = new ConsulScriptedHandler(stored, gap, after);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var message = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.Equal(FarCount + 1, message.Sequence);
    }

    [Fact]
    public async Task SubscribeAsync_TopicNumberGoesBackwards_Resyncs()
    {
        var stored = TopicAt(StoredIndex, NextCount, First, Second, Third);
        var lower = TopicAt(NextIndex, FirstNumber, First);
        var handler = new ConsulScriptedHandler(stored, lower);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var resync = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(resync.IsResync);
    }

    [Fact]
    public async Task SubscribeAsync_IndexGoesBackwards_Resyncs()
    {
        var stored = Stored();
        var reset = TopicAt(LowerIndex, NextCount, First, Second, Third);
        var handler = new ConsulScriptedHandler(stored, reset);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var resync = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(resync.IsResync);
    }

    [Fact]
    public async Task SubscribeAsync_ReadUnavailable_DeliversTheNextMessageWithoutAResync()
    {
        var stored = Stored();
        var next = Published();
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Unavailable, next);
        await using var stream = Subscribe(handler);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        var message = await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);

        Assert.False(message.IsResync);
        Assert.Equal(NextCount, message.Sequence);
    }

    [Fact]
    public async Task SubscribeAsync_TokenCanceledWhileTheNextReadWaits_EndsWithACancellation()
    {
        var stored = Stored();
        var handler = new ConsulScriptedHandler(stored, ConsulScriptedAnswer.Unanswered);
        var service = CreateService(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        await using var stream = service
            .SubscribeAsync(Topic, null, source.Token)
            .GetAsyncEnumerator(source.Token);
        await ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken);
        var next = ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public async Task SubscribeAsync_TopicTheProviderDidNotWrite_ThrowsUnavailable()
    {
        var entry = new ConsulKvEntry
        {
            Key = TopicPath,
            Value = Foreign,
            ModifyIndex = StoredIndex,
        };
        var stored = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(stored);
        await using var stream = Subscribe(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            ConsulStreams.NextAsync(stream, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    [Fact]
    public async Task SubscribeAsync_TwoSubscriptionsOfOneTopic_SendOneBlockingRead()
    {
        var stored = Stored();
        var next = Published();
        var handler = new ConsulScriptedHandler(stored, stored, next);
        var service = CreateService(handler);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var one = service
            .SubscribeAsync(Topic, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        await using var other = service
            .SubscribeAsync(Topic, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        await ConsulStreams.NextAsync(one, cancellationToken);
        await ConsulStreams.NextAsync(other, cancellationToken);

        await ConsulStreams.NextAsync(one, cancellationToken);
        await ConsulStreams.NextAsync(other, cancellationToken);

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(BlockingRoute, requests[2].Target);
    }

    [Fact]
    public async Task SubscribeAsync_TwoSubscriptionsOfOneTopic_EachDeliversTheMessageOfThatRead()
    {
        var stored = Stored();
        var next = Published();
        var handler = new ConsulScriptedHandler(stored, stored, next);
        var service = CreateService(handler);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var one = service
            .SubscribeAsync(Topic, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        await using var other = service
            .SubscribeAsync(Topic, null, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        await ConsulStreams.NextAsync(one, cancellationToken);
        await ConsulStreams.NextAsync(other, cancellationToken);

        var oneMessage = await ConsulStreams.NextAsync(one, cancellationToken);
        var otherMessage = await ConsulStreams.NextAsync(other, cancellationToken);

        Assert.Equal(NextCount, oneMessage.Sequence);
        Assert.Equal(NextCount, otherMessage.Sequence);
    }

    #endregion
}
