// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

public sealed class ConsulFaultClusterTests
{
    private const string NotStarted = "The Consul fault cluster is not started.";

    #region Cluster Property Tests

    [Fact]
    public void Cluster_BeforeTheStart_ThrowsInvalidOperationException()
    {
        var fault = new UnstartedCluster();

        var exception = Assert.Throws<InvalidOperationException>(() => fault.Cluster);

        Assert.Equal(NotStarted, exception.Message);
    }

    #endregion

    #region DisposeAsync Tests

    [Fact]
    public async Task DisposeAsync_BeforeTheStart_Completes()
    {
        var fault = new UnstartedCluster();

        var exception = await Record.ExceptionAsync(() => fault.DisposeAsync().AsTask());

        Assert.Null(exception);
    }

    #endregion

    private sealed class UnstartedCluster() : ConsulFaultCluster(ConsulImages.Release21, false);
}
