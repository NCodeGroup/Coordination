// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdDisposalTests
{
    #region DisposeEachAsync Tests

    [Fact]
    public async Task DisposeEachAsync_WhenOneFails_DisposesTheOthers()
    {
        var fault = new InvalidOperationException("dispose");
        var failing = new Disposable(fault);
        var after = new Disposable(null);

        await Assert.ThrowsAsync<AggregateException>(() =>
            EtcdDisposal.DisposeEachAsync([failing, after], null).AsTask()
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
            EtcdDisposal.DisposeEachAsync([failing], failure).AsTask()
        );

        Assert.Equal<Exception>([failure, fault], exception.InnerExceptions);
    }

    [Fact]
    public async Task DisposeEachAsync_WhenEachSucceedsAfterAFailure_ThrowsNothing()
    {
        var failure = new InvalidOperationException("start");
        var disposable = new Disposable(null);

        await EtcdDisposal.DisposeEachAsync([disposable], failure);

        Assert.True(disposable.Disposed);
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
}
