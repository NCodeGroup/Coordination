// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Consul.Tests.Servers;

public sealed class ConsulDisposalTests
{
    #region DisposeEachAsync Tests

    [Fact]
    public async Task DisposeEachAsync_WhenOneFails_DisposesTheOthers()
    {
        var fault = new InvalidOperationException("dispose");
        var failing = new Disposable(fault);
        var after = new Disposable(null);

        await Assert.ThrowsAsync<AggregateException>(() =>
            ConsulDisposal.DisposeEachAsync([failing, after], null, TimeProvider.System).AsTask()
        );

        Assert.True(after.Disposed);
    }

    [Fact]
    public async Task DisposeEachAsync_WhenOneFailsAfterAFailure_ThrowsBothWithTheFailureFirst()
    {
        var failure = new InvalidOperationException("start");
        var fault = new InvalidOperationException("dispose");
        var failing = new Disposable(fault);

        var exception = await Assert.ThrowsAsync<AggregateException>(() =>
            ConsulDisposal.DisposeEachAsync([failing], failure, TimeProvider.System).AsTask()
        );

        Assert.Equal<Exception>([failure, fault], exception.InnerExceptions);
    }

    [Fact]
    public async Task DisposeEachAsync_WhenEachSucceedsAfterAFailure_ThrowsNothing()
    {
        var failure = new InvalidOperationException("start");
        var disposable = new Disposable(null);

        await ConsulDisposal.DisposeEachAsync([disposable], failure, TimeProvider.System);

        Assert.True(disposable.Disposed);
    }

    [Fact]
    public async Task DisposeEachAsync_WhenADisposalRunsForTheTimeout_ThrowsATimeoutException()
    {
        var time = new FakeTimeProvider();
        var hanging = new HangingDisposable();
        var disposal = ConsulDisposal.DisposeEachAsync([hanging], null, time).AsTask();

        time.Advance(ConsulDisposal.DisposalTimeout);

        var exception = await Assert.ThrowsAsync<AggregateException>(() => disposal);
        var inner = Assert.Single(exception.InnerExceptions);
        Assert.IsType<TimeoutException>(inner);
    }

    [Fact]
    public async Task DisposeEachAsync_WhenADisposalRunsForTheTimeout_DisposesTheNext()
    {
        var time = new FakeTimeProvider();
        var hanging = new HangingDisposable();
        var after = new Disposable(null);
        var disposal = ConsulDisposal.DisposeEachAsync([hanging, after], null, time).AsTask();

        time.Advance(ConsulDisposal.DisposalTimeout);

        await Assert.ThrowsAsync<AggregateException>(() => disposal);
        Assert.True(after.Disposed);
    }

    [Fact]
    public async Task DisposeEachAsync_WhenADisposalEndsJustBeforeTheTimeout_ThrowsNothing()
    {
        var time = new FakeTimeProvider();
        var hanging = new HangingDisposable();
        var disposal = ConsulDisposal.DisposeEachAsync([hanging], null, time).AsTask();
        var justBefore = ConsulDisposal.DisposalTimeout - TimeSpan.FromTicks(1);

        time.Advance(justBefore);
        hanging.Release();

        await disposal;
        Assert.True(disposal.IsCompletedSuccessfully);
    }

    #endregion

    private sealed class Disposable(Exception? fault) : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return fault is null ? ValueTask.CompletedTask : ValueTask.FromException(fault);
        }
    }

    private sealed class HangingDisposable : IAsyncDisposable
    {
        private readonly TaskCompletionSource _released = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        public void Release() => _released.SetResult();

        public ValueTask DisposeAsync() => new(_released.Task);
    }
}
