// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Watches.Tests;

public sealed class ConsulTimedReadTests : IDisposable
{
    private const string Path = "ncode-coordination/prod/ttcell/_r/ta/";

    private const string BlockingRoute =
        "/v1/kv/ncode-coordination/prod/ttcell/_r/ta/?index=7&wait=50000ms";

    private const ulong StoredIndex = 7;

    private const ulong ChangedIndex = 9;

    private const ulong AtStart = 1_767_225_600_000;

    private const ulong JustAfterStart = 1_767_225_600_001;

    private const ulong Deadline = 1_767_225_602_000;

    private const ulong FarDeadline = 1_772_409_600_000;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan BeforeTheDeadline { get; } = TimeSpan.FromSeconds(1);

    private static TimeSpan PastTheDeadline { get; } = TimeSpan.FromSeconds(2);

    private static ConsulRead Blocking { get; } = new() { WaitIndex = StoredIndex };

    private ConsulTestScope Scope { get; } = new();

    private FakeTimeProvider Time { get; } = new(Start);

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer Changed()
    {
        var entry = new ConsulKvEntry { Key = Path, ModifyIndex = ChangedIndex };

        return ConsulScriptedAnswer.Stored(entry) with
        {
            Index = ChangedIndex,
        };
    }

    private ConsulTimedRead CreateRead(ConsulScriptedHandler handler)
    {
        var store = ConsulScriptedServers.CreateStore(Scope, handler, Time);

        return new ConsulTimedRead(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulTimedRead(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region ReadBeforeAsync Tests

    [Fact]
    public async Task ReadBeforeAsync_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var read = CreateRead(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            read.ReadBeforeAsync(null!, Blocking, Deadline, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public async Task ReadBeforeAsync_ChangeBeforeTheDeadline_ReturnsTheRead()
    {
        var changed = Changed();
        var handler = new ConsulScriptedHandler(changed);
        var read = CreateRead(handler);

        var found = await read.ReadBeforeAsync(
            Path,
            Blocking,
            Deadline,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(found);
        Assert.Equal(ChangedIndex, found.Index);
    }

    [Fact]
    public async Task ReadBeforeAsync_ChangeBeforeTheDeadline_SendsTheBlockingRead()
    {
        var changed = Changed();
        var handler = new ConsulScriptedHandler(changed);
        var read = CreateRead(handler);

        await read.ReadBeforeAsync(Path, Blocking, Deadline, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(BlockingRoute, request.Target);
    }

    [Fact]
    public async Task ReadBeforeAsync_DeadlineOneMillisecondAway_SendsTheBlockingRead()
    {
        var changed = Changed();
        var handler = new ConsulScriptedHandler(changed);
        var read = CreateRead(handler);

        await read.ReadBeforeAsync(
            Path,
            Blocking,
            JustAfterStart,
            TestContext.Current.CancellationToken
        );

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ReadBeforeAsync_DeadlineAtTheStart_ReturnsNullWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var read = CreateRead(handler);

        var found = await read.ReadBeforeAsync(
            Path,
            Blocking,
            AtStart,
            TestContext.Current.CancellationToken
        );

        Assert.Null(found);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadBeforeAsync_DeadlinePassesFirst_ReturnsNull()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unanswered);
        var read = CreateRead(handler);
        var reading = read.ReadBeforeAsync(
                Path,
                Blocking,
                Deadline,
                TestContext.Current.CancellationToken
            )
            .AsTask();
        await handler.Holding;

        Time.Advance(PastTheDeadline);
        var found = await reading;

        Assert.Null(found);
    }

    [Fact]
    public async Task ReadBeforeAsync_DeadlineNotYetPassed_KeepsReading()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unanswered);
        var read = CreateRead(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var reading = read.ReadBeforeAsync(Path, Blocking, Deadline, source.Token).AsTask();
        await handler.Holding;

        Time.Advance(BeforeTheDeadline);

        Assert.False(reading.IsCompleted);

        // Not an assertion: the read that the test leaves waiting ends with it.
        await source.CancelAsync();
        await Record.ExceptionAsync(() => reading);
    }

    [Fact]
    public async Task ReadBeforeAsync_DeadlineFurtherThanATimerRuns_ReturnsNullWhenItsTimerEnds()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unanswered);
        var read = CreateRead(handler);
        var longest = TimeSpan.FromMilliseconds(ConsulTimedRead.LongestTimerMilliseconds);
        var reading = read.ReadBeforeAsync(
                Path,
                Blocking,
                FarDeadline,
                TestContext.Current.CancellationToken
            )
            .AsTask();
        await handler.Holding;

        Time.Advance(longest);
        var found = await reading;

        Assert.Null(found);
    }

    [Fact]
    public async Task ReadBeforeAsync_ClockPassesTheDeadlineAsTheTimerStarts_ReturnsNullWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var time = new AdvancingTimeProvider(Start) { AdvanceAtNextTimer = PastTheDeadline };
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);
        var read = new ConsulTimedRead(store);

        var found = await read.ReadBeforeAsync(
            Path,
            Blocking,
            Deadline,
            TestContext.Current.CancellationToken
        );

        Assert.Null(found);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadBeforeAsync_TokenCanceledWhileReading_ThrowsOperationCanceled()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Unanswered);
        var read = CreateRead(handler);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var reading = read.ReadBeforeAsync(Path, Blocking, Deadline, source.Token).AsTask();
        await handler.Holding;

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Fact]
    public async Task ReadBeforeAsync_ReadForbidden_ThrowsAccessDenied()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Forbidden);
        var read = CreateRead(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            read.ReadBeforeAsync(Path, Blocking, Deadline, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    #endregion
}
