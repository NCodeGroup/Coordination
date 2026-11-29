// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using DotNet.Testcontainers.Builders;
using StackExchange.Redis;

namespace NCode.Coordination.Resp.Tests.Servers;

public sealed class RespRestartableServerTests
{
    #region StartAgainAsync Tests

    [RespServerFact]
    public async Task StartAgainAsync_WhenAnotherContainerHoldsThePort_StartsOnceItIsReleased()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var holdDuration = TimeSpan.FromSeconds(2);
        await using var server = await RespRestartableServer.StartAsync(
            RespServers.ValkeyImage,
            [],
            cancellationToken
        );
        var endpoint = server.Endpoint;
        var portText = endpoint[(endpoint.LastIndexOf(':') + 1)..];
        var hostPort = int.Parse(portText, CultureInfo.InvariantCulture);

        await server.StopAsync(cancellationToken);
        var blocker = new ContainerBuilder(RespServers.ValkeyImage)
            .WithPortBinding(hostPort, 6379)
            .Build();
        Task restarting;
        try
        {
            await blocker.StartAsync(cancellationToken);
            restarting = server.StartAgainAsync(cancellationToken).AsTask();
            await Task.Delay(holdDuration, cancellationToken);
            Assert.False(restarting.IsCompleted);
        }
        finally
        {
            await blocker.DisposeAsync();
        }

        await restarting;

        Assert.Equal(endpoint, server.Endpoint);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(server.Endpoint);
        var database = connection.GetDatabase();
        var latency = await database.PingAsync();
        Assert.True(latency >= TimeSpan.Zero);
    }

    #endregion
}
