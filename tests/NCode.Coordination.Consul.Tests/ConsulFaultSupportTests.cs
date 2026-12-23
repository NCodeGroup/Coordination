// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests;

public sealed class ConsulFaultSupportTests
{
    private const int ServerCount = 3;

    private const int FirstServer = 0;

    private const int SecondServer = 1;

    private const int LastServer = ServerCount - 1;

    #region FollowerOf Tests

    [Fact]
    public void FollowerOf_WhenTheLeaderIsNotTheLastServer_ReturnsTheNextServer()
    {
        var follower = ConsulFaultSupport.FollowerOf(FirstServer, ServerCount);

        Assert.Equal(SecondServer, follower);
    }

    [Fact]
    public void FollowerOf_WhenTheLeaderIsTheLastServer_ReturnsTheFirstServer()
    {
        var follower = ConsulFaultSupport.FollowerOf(LastServer, ServerCount);

        Assert.Equal(FirstServer, follower);
    }

    #endregion
}
