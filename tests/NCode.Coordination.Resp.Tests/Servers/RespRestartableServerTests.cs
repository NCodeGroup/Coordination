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
        const string ping = "PING";
        const string pong = "PONG";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = await RespRestartableServer.StartAsync(
            RespServers.ValkeyImage,
            [],
            cancellationToken
        );
        var endpoint = server.Endpoint;
        var separator = endpoint.LastIndexOf(':');
        var portText = endpoint[(separator + 1)..];
        var hostPort = int.Parse(portText, CultureInfo.InvariantCulture);

        await server.StopAsync(cancellationToken);
        Task restarting;
        await using (
            var blocker = new ContainerBuilder(RespServers.ValkeyImage)
                .WithPortBinding(hostPort, RespRestartableServer.Port)
                .Build()
        )
        {
            // The test's premise needs the freed port; another process holding it can't be released from here.
            try
            {
                await blocker.StartAsync(cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                var reason = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Another process took the freed port {hostPort} before the test's blocker could bind it: {exception.Message}"
                );
                Assert.Skip(reason);
            }

            restarting = server.StartAgainAsync(cancellationToken).AsTask();
            var replaced = server.ContainerReplaced;
            await replaced.WaitAsync(RespPorts.StartLimit, cancellationToken);
            Assert.False(restarting.IsCompleted);
        }

        await restarting;

        Assert.Equal(endpoint, server.Endpoint);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(server.Endpoint);
        var database = connection.GetDatabase();
        var reply = await database.ExecuteAsync(ping);
        var text = reply.ToString();
        Assert.Equal(pong, text);
    }

    #endregion
}
