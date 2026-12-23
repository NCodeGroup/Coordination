// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

public sealed class ConsulFaultClusterTests
{
    private const string NotStarted = "The Consul fault cluster is not started.";

    private const int FirstServer = 0;

    #region Cluster Property Tests

    [Fact]
    public void Cluster_BeforeTheStart_ThrowsInvalidOperationException()
    {
        var fault = new ConsulFailoverCluster21();

        var exception = Assert.Throws<InvalidOperationException>(() => fault.Cluster);

        Assert.Equal(NotStarted, exception.Message);
    }

    #endregion

    #region TakeDownAsync Tests

    [Fact]
    public async Task TakeDownAsync_BeforeAFailoverClusterStarts_ThrowsInvalidOperationException()
    {
        var fault = new ConsulFailoverCluster21();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fault.TakeDownAsync(FirstServer, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(NotStarted, exception.Message);
    }

    [Fact]
    public async Task TakeDownAsync_BeforeARestartClusterStarts_ThrowsInvalidOperationException()
    {
        var fault = new ConsulRestartCluster21();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fault.TakeDownAsync(FirstServer, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(NotStarted, exception.Message);
    }

    #endregion

    #region BringBackAsync Tests

    [Fact]
    public async Task BringBackAsync_BeforeAFailoverClusterStarts_ThrowsInvalidOperationException()
    {
        var fault = new ConsulFailoverCluster21();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fault.BringBackAsync(FirstServer, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(NotStarted, exception.Message);
    }

    [Fact]
    public async Task BringBackAsync_BeforeARestartClusterStarts_ThrowsInvalidOperationException()
    {
        var fault = new ConsulRestartCluster21();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fault.BringBackAsync(FirstServer, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(NotStarted, exception.Message);
    }

    #endregion

    #region DisposeAsync Tests

    [Fact]
    public async Task DisposeAsync_BeforeTheStart_Completes()
    {
        var fault = new ConsulFailoverCluster21();

        var exception = await Record.ExceptionAsync(() => fault.DisposeAsync().AsTask());

        Assert.Null(exception);
    }

    #endregion
}
