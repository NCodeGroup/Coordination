// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Watches.Tests;

public sealed class EtcdWatchSubscriberTests
{
    #region TryDeliver Tests

    [Fact]
    public void TryDeliver_AFullQueue_RefusesTheBatch()
    {
        var subscriber = new EtcdWatchSubscriber();
        for (var index = 0; index < EtcdWatchSubscriber.Capacity; index++)
        {
            var queued = subscriber.TryDeliver(EtcdWatchBatch.Resync);
            Assert.True(queued);
        }

        var delivered = subscriber.TryDeliver(EtcdWatchBatch.Resync);

        Assert.False(delivered);
    }

    #endregion

    #region Release Tests

    [Fact]
    public async Task Release_AQueueWithABatch_CompletesTheReaderAfterTheBatch()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var subscriber = new EtcdWatchSubscriber();
        var queued = subscriber.TryDeliver(EtcdWatchBatch.Resync);
        Assert.True(queued);

        subscriber.Release();

        var read = subscriber.Reader.TryRead(out var batch);
        var more = await subscriber.Reader.WaitToReadAsync(cancellationToken);
        Assert.True(read);
        Assert.Same(EtcdWatchBatch.Resync, batch);
        Assert.False(more);
        subscriber.ThrowIfFailed();
    }

    #endregion

    #region Fail Tests

    [Fact]
    public void Fail_NullException_Throws()
    {
        var subscriber = new EtcdWatchSubscriber();

        var exception = Assert.Throws<ArgumentNullException>(() => subscriber.Fail(null!));

        Assert.Equal("exception", exception.ParamName);
    }

    [Fact]
    public async Task Fail_AFailure_CompletesTheReaderAndThrowsTheFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var subscriber = new EtcdWatchSubscriber();
        var failure = new CoordinationException(CoordinationErrorCodes.Unavailable, false, "down");

        subscriber.Fail(failure);

        var more = await subscriber.Reader.WaitToReadAsync(cancellationToken);
        Assert.False(more);
        var thrown = Assert.Throws<CoordinationException>(subscriber.ThrowIfFailed);
        Assert.Same(failure, thrown);
    }

    #endregion
}
