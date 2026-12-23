// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Watches.Tests;

public sealed class ConsulWatchCursorTests : IDisposable
{
    private const string Path = "ncode-coordination/prod/ttcell/_r/ta/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?consistent";

    private const string PrefixReadRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?recurse&consistent";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?index=7&wait=50000ms";

    private const string PrefixBlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?recurse&index=7&wait=50000ms";

    private const string NextBlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?index=9&wait=50000ms";

    private const ulong NoIndex = 0;

    private const ulong LowerIndex = 5;

    private const ulong FirstIndex = 7;

    private const ulong NextIndex = 9;

    private const ulong LaterIndex = 11;

    private const ulong HighestIndex = 13;

    private const ulong NoDeadline = 0;

    private const ulong Deadline = 1_767_225_602_000;

    private const ulong FarDeadline = 1_769_817_602_000;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan PastTheDeadline { get; } = TimeSpan.FromSeconds(2);

    private static TimeSpan PastTheLongestTimer { get; } = TimeSpan.FromDays(25);

    private static TimeSpan Refill { get; } = TimeSpan.FromMilliseconds(250);

    private static TimeSpan ResumePause { get; } = TimeSpan.FromSeconds(1);

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    private ImmediateTimeProvider Pauses { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer At(ulong index)
    {
        var entry = new ConsulKvEntry { Key = Path, ModifyIndex = index };

        return ConsulScriptedAnswer.Stored(entry) with
        {
            Index = index,
        };
    }

    private ConsulWatches CreateWatches(
        ConsulScriptedHandler handler,
        ILogger<ConsulWatches> logger
    )
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        return new ConsulWatches(store, Pauses, logger);
    }

    private ConsulWatchCursor OpenKey(ConsulScriptedHandler handler)
    {
        var logger = NullLogger<ConsulWatches>.Instance;
        var watches = CreateWatches(handler, logger);

        return watches.OpenKey(Path);
    }

    private async ValueTask<ConsulWatchCursor> ReadKeyAsync(
        ConsulScriptedHandler handler,
        CancellationToken cancellationToken
    )
    {
        var cursor = OpenKey(handler);
        await cursor.ReadAsync(cancellationToken);

        return cursor;
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var read = new ConsulRead();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatchCursor(null!, Path, read)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var logger = NullLogger<ConsulWatches>.Instance;
        var watches = CreateWatches(handler, logger);
        var read = new ConsulRead();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatchCursor(watches, null!, read)
        );

        Assert.Equal("path", exception.ParamName);
    }

    #endregion

    #region Index Property Tests

    [Fact]
    public void Index_BeforeTheFirstRead_IsZero()
    {
        var handler = new ConsulScriptedHandler();

        var cursor = OpenKey(handler);

        Assert.Equal(0UL, cursor.Index);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_Key_ReadsTheKeyConsistently()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = OpenKey(handler);

        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task ReadAsync_Prefix_ReadsThePrefixRecursivelyAndConsistently()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var logger = NullLogger<ConsulWatches>.Instance;
        var watches = CreateWatches(handler, logger);
        var cursor = watches.OpenPrefix(Path);

        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(PrefixReadRoute, request.Target);
    }

    [Fact]
    public async Task ReadAsync_Answer_TakesItsIndex()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = OpenKey(handler);

        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FirstIndex, cursor.Index);
    }

    [Fact]
    public async Task ReadAsync_ReadForbidden_ThrowsAccessDenied()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Forbidden);
        var cursor = OpenKey(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            cursor.ReadAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    [Fact]
    public async Task ReadAsync_Twice_ThrowsInvalidOperationWithoutARead()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cursor.ReadAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Single(handler.Requests);
    }

    #endregion

    #region NextAsync Tests

    [Fact]
    public async Task NextAsync_Key_ReadsInABlockingReadFromTheLastIndex()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task NextAsync_Prefix_ReadsRecursivelyInABlockingReadFromTheLastIndex()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var logger = NullLogger<ConsulWatches>.Instance;
        var watches = CreateWatches(handler, logger);
        var cursor = watches.OpenPrefix(Path);
        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(PrefixBlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task NextAsync_AnswerAtAGreaterIndex_ReturnsIt()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, answer.Read.Index);
    }

    [Fact]
    public async Task NextAsync_AnswerAtAGreaterIndex_IsNotAReset()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.False(answer.Reset);
    }

    [Fact]
    public async Task NextAsync_AnswerAtAGreaterIndex_TakesItsIndex()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, cursor.Index);
    }

    [Fact]
    public async Task NextAsync_AnswerAtTheLastIndex_ReadsAgainAndReturnsTheNextChange()
    {
        var first = At(FirstIndex);
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, same, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, answer.Read.Index);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task NextAsync_AnswerAtALowerIndex_ReturnsItAsAReset()
    {
        var first = At(FirstIndex);
        var lower = At(LowerIndex);
        var handler = new ConsulScriptedHandler(first, lower);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(LowerIndex, answer.Read.Index);
        Assert.True(answer.Reset);
    }

    [Fact]
    public async Task NextAsync_AnswerAtALowerIndex_TakesItsIndex()
    {
        var first = At(FirstIndex);
        var lower = At(LowerIndex);
        var handler = new ConsulScriptedHandler(first, lower);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(LowerIndex, cursor.Index);
    }

    [Fact]
    public async Task NextAsync_ReadUnavailable_ReadsAgainFromTheSameIndex()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unavailable, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(BlockingRoute, requests[2].Target);
    }

    [Fact]
    public async Task NextAsync_ReadUnavailable_ReturnsTheAnswerOfTheReadMadeAgain()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unavailable, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, answer.Read.Index);
    }

    [Fact]
    public async Task NextAsync_ReadUnavailable_PausesForTheResumePause()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unavailable, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        var pause = Assert.Single(Pauses.DueTimes);
        Assert.Equal(ResumePause, pause);
    }

    [Fact]
    public async Task NextAsync_ReadUnavailable_LogsWatchReadFailedAsAWarning()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unavailable, next);
        var logger = new FakeLogger<ConsulWatches>();
        var watches = CreateWatches(handler, logger);
        var cursor = watches.OpenKey(Path);
        await cursor.ReadAsync(TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal(EventIds.WatchReadFailed, record.Id.Id);
    }

    [Fact]
    public async Task NextAsync_ReadForbidden_ThrowsAccessDenied()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Forbidden);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            cursor.NextAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    [Fact]
    public async Task NextAsync_TwoReadsOfTheBurst_GoOutWithoutAPause()
    {
        var first = At(FirstIndex);
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, same, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Empty(Pauses.DueTimes);
    }

    [Fact]
    public async Task NextAsync_ReadAfterTheBurst_PausesUntilTheRefill()
    {
        var first = At(FirstIndex);
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, same, same, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextAsync(TestContext.Current.CancellationToken);

        var pause = Assert.Single(Pauses.DueTimes);
        Assert.Equal(Refill, pause);
    }

    [Fact]
    public async Task NextAsync_TokenCanceledWhileReading_ThrowsOperationCanceled()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var cursor = await ReadKeyAsync(handler, source.Token);
        var reading = cursor.NextAsync(source.Token).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Fact]
    public async Task NextAsync_BeforeTheFirstRead_ThrowsInvalidOperation()
    {
        var handler = new ConsulScriptedHandler();
        var cursor = OpenKey(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cursor.NextAsync(TestContext.Current.CancellationToken).AsTask()
        );
    }

    [Fact]
    public async Task NextAsync_AfterDispose_ThrowsInvalidOperation()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        cursor.Dispose();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cursor.NextAsync(TestContext.Current.CancellationToken).AsTask()
        );
    }

    [Fact]
    public async Task NextAsync_TokenCanceledBeforeTheWait_ThrowsOperationCanceledWithoutABlockingRead()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            cursor.NextAsync(source.Token).AsTask()
        );

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task NextAsync_AnswerWithoutAnIndex_ReturnsItAsAReset()
    {
        var first = At(FirstIndex);
        var entry = new ConsulKvEntry { Key = Path, ModifyIndex = NextIndex };
        var unindexed = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(first, unindexed);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NoIndex, answer.Read.Index);
        Assert.True(answer.Reset);
    }

    [Fact]
    public async Task NextAsync_TwoWatchesOfOneKey_SendOneBlockingRead()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, first, next);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        var other = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await other.ReadAsync(TestContext.Current.CancellationToken);

        await one.NextAsync(TestContext.Current.CancellationToken);
        await other.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(BlockingRoute, requests[2].Target);
    }

    [Fact]
    public async Task NextAsync_TwoWatchesOfOneKey_EachTakesTheAnswer()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, first, next);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        var other = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await other.ReadAsync(TestContext.Current.CancellationToken);

        var oneAnswer = await one.NextAsync(TestContext.Current.CancellationToken);
        var otherAnswer = await other.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, oneAnswer.Read.Index);
        Assert.False(oneAnswer.Reset);
        Assert.Equal(NextIndex, otherAnswer.Read.Index);
        Assert.False(otherAnswer.Reset);
    }

    [Fact]
    public async Task NextAsync_WatchesOfAKeyAndAPrefixOfOnePath_ReadInLoopsOfTheirOwn()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, first, next, next);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var key = watches.OpenKey(Path);
        var prefix = watches.OpenPrefix(Path);
        await key.ReadAsync(TestContext.Current.CancellationToken);
        await prefix.ReadAsync(TestContext.Current.CancellationToken);

        await key.NextAsync(TestContext.Current.CancellationToken);
        await prefix.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(4, requests.Count);
        Assert.Equal(BlockingRoute, requests[2].Target);
        Assert.Equal(PrefixBlockingRoute, requests[3].Target);
    }

    [Fact]
    public async Task NextAsync_LoopPastTheWatchsRead_TakesTheLoopsAnswerWithoutARead()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next, first);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await one.NextAsync(TestContext.Current.CancellationToken);
        var other = watches.OpenKey(Path);
        await other.ReadAsync(TestContext.Current.CancellationToken);

        var answer = await other.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, answer.Read.Index);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task NextAsync_LoopPastTheWatchsRead_TakesTheLoopsAnswerAsNoReset()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next, first);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await one.NextAsync(TestContext.Current.CancellationToken);
        var other = watches.OpenKey(Path);
        await other.ReadAsync(TestContext.Current.CancellationToken);

        var answer = await other.NextAsync(TestContext.Current.CancellationToken);

        Assert.False(answer.Reset);
    }

    [Fact]
    public async Task NextAsync_LoopAnswerBelowTheWatchsRead_WaitsForAGreaterIndex()
    {
        var first = At(FirstIndex);
        var later = At(LaterIndex);
        var next = At(NextIndex);
        var highest = At(HighestIndex);
        var handler = new ConsulScriptedHandler(first, later, next, highest);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        var other = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await other.ReadAsync(TestContext.Current.CancellationToken);
        await one.NextAsync(TestContext.Current.CancellationToken);

        var answer = await other.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(HighestIndex, answer.Read.Index);
        Assert.Equal(4, requests.Count);
        Assert.Equal(NextBlockingRoute, requests[3].Target);
    }

    [Fact]
    public async Task NextAsync_IndexGoesBackwards_ResetsEveryWatchOfTheKey()
    {
        var first = At(FirstIndex);
        var lower = At(LowerIndex);
        var handler = new ConsulScriptedHandler(first, first, lower);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        var other = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await other.ReadAsync(TestContext.Current.CancellationToken);

        var oneAnswer = await one.NextAsync(TestContext.Current.CancellationToken);
        var otherAnswer = await other.NextAsync(TestContext.Current.CancellationToken);

        Assert.True(oneAnswer.Reset);
        Assert.True(otherAnswer.Reset);
    }

    #endregion

    #region NextBeforeAsync Tests

    [Fact]
    public async Task NextBeforeAsync_NoDeadline_ReturnsTheNextChange()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextBeforeAsync(
            NoDeadline,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(answer);
        Assert.Equal(NextIndex, answer.Read.Index);
    }

    [Fact]
    public async Task NextBeforeAsync_ChangeBeforeTheDeadline_ReturnsIt()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        Assert.NotNull(answer);
        Assert.Equal(NextIndex, answer.Read.Index);
    }

    [Fact]
    public async Task NextBeforeAsync_ChangeBeforeTheDeadline_ReadsInABlockingReadFromTheLastIndex()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task NextBeforeAsync_AnswerAtTheLastIndex_ReadsAgainAndReturnsTheNextChange()
    {
        var first = At(FirstIndex);
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, same, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        Assert.NotNull(answer);
        Assert.Equal(NextIndex, answer.Read.Index);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task NextBeforeAsync_DeadlinePassesFirst_ReturnsNull()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        var reading = cursor
            .NextBeforeAsync(Deadline, TestContext.Current.CancellationToken)
            .AsTask();
        await handler.Holding;

        Time.Advance(PastTheDeadline);
        var answer = await reading;

        Assert.Null(answer);
    }

    [Fact]
    public async Task NextBeforeAsync_DeadlinePassesFirst_KeepsTheLastIndex()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        var reading = cursor
            .NextBeforeAsync(Deadline, TestContext.Current.CancellationToken)
            .AsTask();
        await handler.Holding;

        Time.Advance(PastTheDeadline);
        await reading;

        Assert.Equal(FirstIndex, cursor.Index);
    }

    [Fact]
    public async Task NextBeforeAsync_ReadUnavailable_ReadsAgainFromTheSameIndex()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unavailable, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(BlockingRoute, requests[2].Target);
    }

    [Fact]
    public async Task NextBeforeAsync_ReadUnavailable_ReturnsTheAnswerOfTheReadMadeAgain()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unavailable, next);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        Assert.NotNull(answer);
        Assert.Equal(NextIndex, answer.Read.Index);
    }

    [Fact]
    public async Task NextBeforeAsync_DeadlinePassesFirst_KeepsTheLoopsReadInFlight()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        var reading = cursor
            .NextBeforeAsync(Deadline, TestContext.Current.CancellationToken)
            .AsTask();
        await handler.Holding;
        Time.Advance(PastTheDeadline);
        await reading;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );

        var waiting = cursor.NextAsync(source.Token).AsTask();

        Assert.Equal(2, handler.Requests.Count);
        await source.CancelAsync();
        await Assert.ThrowsAsync<TaskCanceledException>(() => waiting);
    }

    [Fact]
    public async Task NextBeforeAsync_BeforeTheFirstRead_ThrowsInvalidOperation()
    {
        var handler = new ConsulScriptedHandler();
        var cursor = OpenKey(handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken).AsTask()
        );
    }

    [Fact]
    public async Task NextBeforeAsync_AfterDispose_ThrowsInvalidOperation()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        cursor.Dispose();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken).AsTask()
        );
    }

    [Fact]
    public async Task NextBeforeAsync_TokenCanceledBeforeTheWait_ThrowsOperationCanceledWithoutABlockingRead()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            cursor.NextBeforeAsync(Deadline, source.Token).AsTask()
        );

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task NextBeforeAsync_TokenCanceledWhileWaiting_ThrowsOperationCanceled()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var waiting = cursor.NextBeforeAsync(Deadline, source.Token).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public async Task NextBeforeAsync_ReadForbidden_ThrowsAccessDenied()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Forbidden);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    [Fact]
    public async Task NextBeforeAsync_AnswerAtALowerIndex_ReturnsItAsAReset()
    {
        var first = At(FirstIndex);
        var lower = At(LowerIndex);
        var handler = new ConsulScriptedHandler(first, lower);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);

        var answer = await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        Assert.NotNull(answer);
        Assert.Equal(LowerIndex, answer.Read.Index);
        Assert.True(answer.Reset);
    }

    [Fact]
    public async Task NextBeforeAsync_DeadlineAlreadyPassed_ReturnsNullWithoutABlockingRead()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        Time.Advance(PastTheDeadline);

        var answer = await cursor.NextBeforeAsync(Deadline, TestContext.Current.CancellationToken);

        Assert.Null(answer);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task NextBeforeAsync_DeadlineFurtherThanTheLongestTimer_ReturnsNullOnceTheTimerEnds()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        var waiting = cursor
            .NextBeforeAsync(FarDeadline, TestContext.Current.CancellationToken)
            .AsTask();
        await handler.Holding;

        Time.Advance(PastTheLongestTimer);
        var answer = await waiting;

        Assert.Null(answer);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_BeforeTheFirstRead_SendsNothing()
    {
        var handler = new ConsulScriptedHandler();
        var cursor = OpenKey(handler);

        cursor.Dispose();

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Dispose_LastWatch_CancelsTheLoopsRead()
    {
        var first = At(FirstIndex);
        var handler = new ConsulScriptedHandler(first, ConsulScriptedAnswer.Unanswered);
        var cursor = await ReadKeyAsync(handler, TestContext.Current.CancellationToken);
        var reading = cursor.NextAsync(TestContext.Current.CancellationToken).AsTask();
        await handler.Holding;

        cursor.Dispose();

        await Assert.ThrowsAsync<TaskCanceledException>(() => reading);
    }

    [Fact]
    public async Task Dispose_OneOfTwoWatches_KeepsTheLoopForTheOther()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, first, next, first);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        var other = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await other.ReadAsync(TestContext.Current.CancellationToken);
        await one.NextAsync(TestContext.Current.CancellationToken);
        one.Dispose();
        var joining = watches.OpenKey(Path);
        await joining.ReadAsync(TestContext.Current.CancellationToken);

        var answer = await joining.NextAsync(TestContext.Current.CancellationToken);

        Assert.Equal(NextIndex, answer.Read.Index);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task Dispose_Twice_LeavesTheLoopOnce()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, first, next, first);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        var other = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await other.ReadAsync(TestContext.Current.CancellationToken);
        await one.NextAsync(TestContext.Current.CancellationToken);
        one.Dispose();

        one.Dispose();

        var joining = watches.OpenKey(Path);
        await joining.ReadAsync(TestContext.Current.CancellationToken);
        var answer = await joining.NextAsync(TestContext.Current.CancellationToken);
        Assert.Equal(NextIndex, answer.Read.Index);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task Dispose_LastWatch_LetsTheNextWatchReadALoopOfItsOwn()
    {
        var first = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(first, next, first, next);
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var one = watches.OpenKey(Path);
        await one.ReadAsync(TestContext.Current.CancellationToken);
        await one.NextAsync(TestContext.Current.CancellationToken);
        one.Dispose();
        var joining = watches.OpenKey(Path);
        await joining.ReadAsync(TestContext.Current.CancellationToken);

        await joining.NextAsync(TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(4, requests.Count);
        Assert.Equal(BlockingRoute, requests[3].Target);
    }

    #endregion
}
