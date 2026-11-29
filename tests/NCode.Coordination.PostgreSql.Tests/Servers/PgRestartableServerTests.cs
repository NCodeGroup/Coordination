// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Npgsql;
using Testcontainers.PostgreSql;

namespace NCode.Coordination.PostgreSql.Tests.Servers;

public sealed class PgRestartableServerTests
{
    private static async ValueTask<string> ReadAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };

        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand("SELECT value FROM kept", connection);
        var value = await command.ExecuteScalarAsync(cancellationToken);

        return Assert.IsType<string>(value);
    }

    #region StartAgainAsync Tests

    [PgServerFact]
    public async Task StartAgainAsync_AfterStop_KeepsTheEndpointAndTheData()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = await PgRestartableServer.StartAsync(cancellationToken);
        var endpoint = server.ConnectionString;
        await PgServers.ExecuteAsAdminAsync(
            endpoint,
            "CREATE TABLE kept (value text); INSERT INTO kept VALUES ('kept')",
            cancellationToken
        );

        await server.StopAsync(cancellationToken);
        await server.StartAgainAsync(cancellationToken);

        Assert.Equal(endpoint, server.ConnectionString);
        var value = await ReadAsync(server.ConnectionString, cancellationToken);
        Assert.Equal("kept", value);
    }

    [PgServerFact]
    public async Task StartAgainAsync_WhenAnotherContainerHoldsThePort_StartsOnceItIsReleased()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var holdDuration = TimeSpan.FromSeconds(2);
        await using var server = await PgRestartableServer.StartAsync(cancellationToken);
        var endpoint = server.ConnectionString;
        var builder = new NpgsqlConnectionStringBuilder(endpoint);
        var hostPort = builder.Port;
        await PgServers.ExecuteAsAdminAsync(
            endpoint,
            "CREATE TABLE kept (value text); INSERT INTO kept VALUES ('kept')",
            cancellationToken
        );

        await server.StopAsync(cancellationToken);
        var blocker = new PostgreSqlBuilder(PgServers.Image19)
            .WithPortBinding(hostPort, 5432)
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

        Assert.Equal(endpoint, server.ConnectionString);
        var value = await ReadAsync(server.ConnectionString, cancellationToken);
        Assert.Equal("kept", value);
    }

    #endregion
}
