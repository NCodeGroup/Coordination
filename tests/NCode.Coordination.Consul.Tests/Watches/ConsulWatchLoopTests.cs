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

public sealed class ConsulWatchLoopTests : IDisposable
{
    private const string Path = "ncode-coordination/prod/ttcell/_r/ta/";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?index=7&wait=50000ms";

    private const string NextBlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?index=9&wait=50000ms";

    private const string PrefixBlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?recurse&index=7&wait=50000ms";

    private const ulong NoIndex = 0;

    private const ulong LowerIndex = 5;

    private const ulong FirstIndex = 7;

    private const ulong NextIndex = 9;

    private const ulong LaterIndex = 11;

    private const long NothingSeen = 0;

    private const long FirstSeen = 1;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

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

    private static ConsulKvRead ReadAt(ulong index) => new([], index);

    private ConsulWatches CreateWatches(
        ConsulScriptedHandler handler,
        ILogger<ConsulWatches> logger
    )
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        return new ConsulWatches(store, Pauses, logger);
    }

    private ConsulWatchLoop CreateLoop(ConsulScriptedHandler handler, ConsulRead read)
    {
        var logger = NullLogger<ConsulWatches>.Instance;
        var watches = CreateWatches(handler, logger);
        var opened = ReadAt(FirstIndex);

        return new ConsulWatchLoop(watches, Path, read, opened);
    }

    private ConsulWatchLoop CreateKeyLoop(ConsulScriptedHandler handler)
    {
        var read = new ConsulRead();

        return CreateLoop(handler, read);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var read = new ConsulRead();
        var opened = ReadAt(FirstIndex);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatchLoop(null!, Path, read, opened)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var read = new ConsulRead();
        var opened = ReadAt(FirstIndex);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatchLoop(watches, null!, read, opened)
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullOpened_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var watches = CreateWatches(handler, NullLogger<ConsulWatches>.Instance);
        var read = new ConsulRead();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatchLoop(watches, Path, read, null!)
        );

        Assert.Equal("opened", exception.ParamName);
    }

    #endregion

    #region ResumePause Property Tests

    [Fact]
    public void ResumePause_Always_IsOneSecond()
    {
        Assert.Equal(ResumePause, ConsulWatchLoop.ResumePause);
    }

    #endregion

    #region Path Property Tests

    [Fact]
    public void Path_Always_IsThePathGiven()
    {
        var handler = new ConsulScriptedHandler();

        var loop = CreateKeyLoop(handler);

        Assert.Equal(Path, loop.Path);
    }

    #endregion

    #region Read Property Tests

    [Fact]
    public void Read_Always_IsTheReadGiven()
    {
        var handler = new ConsulScriptedHandler();
        var read = new ConsulRead { Recurse = true };

        var loop = CreateLoop(handler, read);

        Assert.Equal(read, loop.Read);
    }

    #endregion

    #region Users Property Tests

    [Fact]
    public void Users_AtTheStart_IsZero()
    {
        var handler = new ConsulScriptedHandler();

        var loop = CreateKeyLoop(handler);

        Assert.Equal(0, loop.Users);
    }

    #endregion

    #region Snapshot Tests

    [Fact]
    public void Snapshot_BeforeTheFirstStep_HoldsTheFirstAnswer()
    {
        var handler = new ConsulScriptedHandler();
        var logger = NullLogger<ConsulWatches>.Instance;
        var watches = CreateWatches(handler, logger);
        var read = new ConsulRead();
        var opened = ReadAt(FirstIndex);
        var loop = new ConsulWatchLoop(watches, Path, read, opened);

        var (latest, generation, resetGeneration) = loop.Snapshot();

        Assert.Same(opened, latest);
        Assert.Equal(0, generation);
        Assert.Equal(0, resetGeneration);
    }

    #endregion

    #region Next Tests

    [Fact]
    public async Task Next_Key_ReadsInABlockingReadFromTheLastIndex()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(BlockingRoute, request.Target);
    }

    [Fact]
    public async Task Next_Prefix_ReadsRecursivelyInABlockingReadFromTheLastIndex()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(next);
        var read = new ConsulRead { Recurse = true };
        var loop = CreateLoop(handler, read);

        await loop.Next(NothingSeen);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(PrefixBlockingRoute, request.Target);
    }

    [Fact]
    public async Task Next_AnswerAtAGreaterIndex_KeepsItAsTheLatest()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var (latest, generation, resetGeneration) = loop.Snapshot();
        Assert.Equal(NextIndex, latest.Index);
        Assert.Equal(1, generation);
        Assert.Equal(0, resetGeneration);
    }

    [Fact]
    public async Task Next_AnswerAtTheLastIndex_ReadsAgainUntilTheIndexDiffers()
    {
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(same, next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var (latest, generation, _) = loop.Snapshot();
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(NextIndex, latest.Index);
        Assert.Equal(1, generation);
    }

    [Fact]
    public async Task Next_AnswerAtALowerIndex_MarksAReset()
    {
        var lower = At(LowerIndex);
        var handler = new ConsulScriptedHandler(lower);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var (latest, generation, resetGeneration) = loop.Snapshot();
        Assert.Equal(LowerIndex, latest.Index);
        Assert.Equal(1, generation);
        Assert.Equal(1, resetGeneration);
    }

    [Fact]
    public async Task Next_AnswerWithoutAnIndex_MarksAReset()
    {
        var entry = new ConsulKvEntry { Key = Path, ModifyIndex = NextIndex };
        var unindexed = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(unindexed);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var (latest, _, resetGeneration) = loop.Snapshot();
        Assert.Equal(NoIndex, latest.Index);
        Assert.Equal(1, resetGeneration);
    }

    [Fact]
    public async Task Next_AfterAStepCompleted_ReadsFromTheIndexItKept()
    {
        var next = At(NextIndex);
        var later = At(LaterIndex);
        var handler = new ConsulScriptedHandler(next, later);
        var loop = CreateKeyLoop(handler);
        await loop.Next(NothingSeen);

        await loop.Next(FirstSeen);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(NextBlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task Next_WhileAStepReads_ReturnsThatStep()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unanswered);
        var loop = CreateKeyLoop(handler);
        var first = loop.Next(NothingSeen);
        await handler.Holding;

        var second = loop.Next(NothingSeen);

        Assert.Same(first, second);
        Assert.Single(handler.Requests);
        loop.Stop();
    }

    [Fact]
    public async Task Next_AnAnswerWasKeptSinceTheWatchLooked_ReturnsACompletedStepWithoutARead()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(next);
        var loop = CreateKeyLoop(handler);
        await loop.Next(NothingSeen);

        var step = loop.Next(NothingSeen);

        Assert.True(step.IsCompletedSuccessfully);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Next_ReadUnavailable_ReadsAgainFromTheSameIndex()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unavailable, next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task Next_ReadUnavailable_PausesForTheResumePause()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unavailable, next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var pause = Assert.Single(Pauses.DueTimes);
        Assert.Equal(ResumePause, pause);
    }

    [Fact]
    public async Task Next_ReadUnavailable_LogsWatchReadFailedAsAWarning()
    {
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unavailable, next);
        var logger = new FakeLogger<ConsulWatches>();
        var watches = CreateWatches(handler, logger);
        var read = new ConsulRead();
        var opened = ReadAt(FirstIndex);
        var loop = new ConsulWatchLoop(watches, Path, read, opened);

        await loop.Next(NothingSeen);

        var records = logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal(EventIds.WatchReadFailed, record.Id.Id);
    }

    [Fact]
    public async Task Next_ReadForbidden_FailsTheStepAsAccessDenied()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Forbidden);
        var loop = CreateKeyLoop(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            loop.Next(NothingSeen)
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    [Fact]
    public async Task Next_TwoReadsOfTheBurst_GoOutWithoutAPause()
    {
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(same, next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        Assert.Empty(Pauses.DueTimes);
    }

    [Fact]
    public async Task Next_ReadAfterTheBurst_PausesUntilTheRefill()
    {
        var same = At(FirstIndex);
        var next = At(NextIndex);
        var handler = new ConsulScriptedHandler(same, same, next);
        var loop = CreateKeyLoop(handler);

        await loop.Next(NothingSeen);

        var pause = Assert.Single(Pauses.DueTimes);
        Assert.Equal(Refill, pause);
    }

    #endregion

    #region Stop Tests

    [Fact]
    public async Task Stop_WhileAStepReads_CancelsTheStep()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unanswered);
        var loop = CreateKeyLoop(handler);
        var step = loop.Next(NothingSeen);
        await handler.Holding;

        loop.Stop();

        await Assert.ThrowsAsync<TaskCanceledException>(() => step);
    }

    [Fact]
    public async Task Stop_BeforeTheFirstStep_CancelsTheStepWithoutARead()
    {
        var handler = new ConsulScriptedHandler();
        var loop = CreateKeyLoop(handler);

        loop.Stop();

        await Assert.ThrowsAsync<OperationCanceledException>(() => loop.Next(NothingSeen));
        Assert.Empty(handler.Requests);
    }

    #endregion
}
