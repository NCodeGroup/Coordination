// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulReleaseWaitTests : IDisposable
{
    private const string Path = "ncode-coordination/prod/ttcell/_l/tres/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?consistent";

    private const string RecursiveRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?recurse&consistent";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?index=1&wait=50000ms";

    private const string RecursiveBlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?recurse&index=1&wait=50000ms";

    private const ulong NoDeadline = 0;

    private const ulong Deadline = 1_767_225_602_000;

    private const ulong FarDeadline = 1_772_409_600_000;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan BeforeTheDeadline { get; } = TimeSpan.FromSeconds(1);

    private static TimeSpan PastTheDeadline { get; } = TimeSpan.FromSeconds(2);

    private static Func<ConsulKvRead, long, ulong?> HeldUntilItsFlags { get; } =
        (found, _) => found.Entries.IsEmpty ? null : found.Entries[0].Flags;

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer Held(ulong deadline)
    {
        var entry = new ConsulKvEntry { Key = Path, Flags = deadline };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private ConsulReleaseWait CreateWait(ConsulScriptedHandler handler)
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        return new ConsulReleaseWait(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulReleaseWait(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region WaitForKeyAsync Tests

    [Fact]
    public async Task WaitForKeyAsync_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var wait = CreateWait(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            wait.WaitForKeyAsync(null!, HeldUntilItsFlags, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public async Task WaitForKeyAsync_NullHeld_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var wait = CreateWait(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            wait.WaitForKeyAsync(Path, null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("held", exception.ParamName);
    }

    [Fact]
    public async Task WaitForKeyAsync_ReleasedAtTheFirstRead_CompletesAfterOneConsistentRead()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var wait = CreateWait(handler);

        await wait.WaitForKeyAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ReadRoute, request.Target);
    }

    [Fact]
    public async Task WaitForKeyAsync_HeldWithoutADeadline_ReadsAgainInABlockingReadFromTheIndexRead()
    {
        var held = Held(NoDeadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.NotFound);
        var wait = CreateWait(handler);

        await wait.WaitForKeyAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task WaitForKeyAsync_HeldUntilADeadlineWhenTheBlockingReadFindsItReleased_Completes()
    {
        var held = Held(Deadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.NotFound);
        var wait = CreateWait(handler);

        await wait.WaitForKeyAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(BlockingRoute, requests[1].Target);
    }

    [Fact]
    public async Task WaitForKeyAsync_HeldUntilADeadlineBeforeItPasses_KeepsWaitingUntilCanceled()
    {
        var held = Held(Deadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.Unanswered);
        var wait = CreateWait(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var waiting = wait.WaitForKeyAsync(Path, HeldUntilItsFlags, source.Token).AsTask();
        await handler.Holding;

        Time.Advance(BeforeTheDeadline);

        Assert.False(waiting.IsCompleted);
        await source.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public async Task WaitForKeyAsync_HeldUntilADeadlineThatPasses_ReadsTheKeyConsistentlyAgain()
    {
        var held = Held(Deadline);
        var handler = new ConsulScriptedHandler(
            held,
            ConsulScriptedAnswer.Unanswered,
            ConsulScriptedAnswer.NotFound
        );
        var wait = CreateWait(handler);
        var waiting = wait.WaitForKeyAsync(
                Path,
                HeldUntilItsFlags,
                TestContext.Current.CancellationToken
            )
            .AsTask();
        await handler.Holding;

        Time.Advance(PastTheDeadline);
        await waiting;

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(ReadRoute, requests[2].Target);
    }

    [Fact]
    public async Task WaitForKeyAsync_HeldUntilADeadlineFurtherThanATimerRuns_ReadsTheKeyConsistentlyAgainWhenItsTimerEnds()
    {
        var held = Held(FarDeadline);
        var handler = new ConsulScriptedHandler(
            held,
            ConsulScriptedAnswer.Unanswered,
            ConsulScriptedAnswer.NotFound
        );
        var wait = CreateWait(handler);
        var longest = TimeSpan.FromMilliseconds(ConsulReleaseWait.LongestTimerMilliseconds);
        var waiting = wait.WaitForKeyAsync(
                Path,
                HeldUntilItsFlags,
                TestContext.Current.CancellationToken
            )
            .AsTask();
        await Task.WhenAny(handler.Holding, waiting);

        Time.Advance(longest);
        await waiting;

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        Assert.Equal(ReadRoute, requests[2].Target);
    }

    [Fact]
    public async Task WaitForKeyAsync_TokenCanceledWhileHeld_ThrowsOperationCanceled()
    {
        var held = Held(Deadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.Unanswered);
        var wait = CreateWait(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var waiting = wait.WaitForKeyAsync(Path, HeldUntilItsFlags, source.Token).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public async Task WaitForKeyAsync_ClockPassesTheDeadlineAsTheTimerStarts_ReadsTheKeyConsistentlyAgain()
    {
        var held = Held(Deadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.NotFound);
        var time = new AdvancingTimeProvider(Start) { AdvanceAtNextTimer = PastTheDeadline };
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var wait = new ConsulReleaseWait(store);

        await wait.WaitForKeyAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(ReadRoute, requests[1].Target);
    }

    [Fact]
    public async Task WaitForKeyAsync_FirstReadForbidden_ThrowsAccessDenied()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Forbidden);
        var wait = CreateWait(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            wait.WaitForKeyAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    [Fact]
    public async Task WaitForKeyAsync_BlockingReadForbidden_ThrowsAccessDenied()
    {
        var held = Held(Deadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.Forbidden);
        var wait = CreateWait(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            wait.WaitForKeyAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    #endregion

    #region WaitForKeysAsync Tests

    [Fact]
    public async Task WaitForKeysAsync_NullPrefix_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var wait = CreateWait(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            wait.WaitForKeysAsync(null!, HeldUntilItsFlags, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("prefix", exception.ParamName);
    }

    [Fact]
    public async Task WaitForKeysAsync_NullHeld_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var wait = CreateWait(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            wait.WaitForKeysAsync(Path, null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("held", exception.ParamName);
    }

    [Fact]
    public async Task WaitForKeysAsync_ReleasedAtTheFirstRead_CompletesAfterOneConsistentRecursiveRead()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var wait = CreateWait(handler);

        await wait.WaitForKeysAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(RecursiveRoute, request.Target);
    }

    [Fact]
    public async Task WaitForKeysAsync_HeldWithoutADeadline_ReadsAgainInABlockingRecursiveRead()
    {
        var held = Held(NoDeadline);
        var handler = new ConsulScriptedHandler(held, ConsulScriptedAnswer.NotFound);
        var wait = CreateWait(handler);

        await wait.WaitForKeysAsync(Path, HeldUntilItsFlags, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(RecursiveBlockingRoute, requests[1].Target);
    }

    #endregion

    private sealed class AdvancingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
    {
        public TimeSpan? AdvanceAtNextTimer { get; set; }

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            if (AdvanceAtNextTimer is { } by)
            {
                AdvanceAtNextTimer = null;
                Advance(by);
            }

            return base.CreateTimer(callback, state, dueTime, period);
        }
    }
}
