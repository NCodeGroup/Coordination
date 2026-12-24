// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(NCode.Coordination.PostgreSql.Tests.Servers.PgServers))]

namespace NCode.Coordination.PostgreSql.Tests.Servers;

/// <summary>
/// Starts PostgreSQL 19 and PostgreSQL 15 with durable settings, and one PostgreSQL 19 with the module's unsafe
/// defaults, in Docker for the whole test run, when <see cref="EnvironmentVariable"/> is <c>docker</c>.
/// </summary>
public sealed class PgServers : IAsyncLifetime
{
    /// <summary>
    /// The environment variable that turns the server tests on when its value is <c>docker</c>.
    /// </summary>
    public const string EnvironmentVariable = "NCODE_COORDINATION_POSTGRESQL_SERVERS";

    /// <summary>
    /// The name of the non-superuser role that the conformance tests connect as.
    /// </summary>
    public const string Role = "coordinator";

    /// <summary>
    /// The password of <see cref="Role"/>.
    /// </summary>
    public const string RolePassword = "coordinator";

    /// <summary>
    /// The name of the database that the servers create and the tests use.
    /// </summary>
    private const string Database = "postgres";

    /// <summary>
    /// Gets a value indicating whether the server tests run.
    /// </summary>
    public static bool Enabled =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) == "docker";

    /// <summary>
    /// Copies a connection string with another user and password.
    /// </summary>
    /// <param name="adminConnectionString">The connection string to copy.</param>
    /// <param name="role">The user name of the copy.</param>
    /// <param name="password">The password of the copy.</param>
    /// <returns>The connection string of the copy.</returns>
    internal static string AsRole(string adminConnectionString, string role, string password)
    {
        var builder = new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Username = role,
            Password = password,
        };

        return builder.ConnectionString;
    }

    /// <summary>
    /// Runs one command on a server through a connection of its own.
    /// </summary>
    /// <param name="adminConnectionString">The connection string of the user that runs the command.</param>
    /// <param name="sql">The text of the command.</param>
    /// <param name="cancellationToken">A token that cancels the command.</param>
    /// <returns>A task that completes when the command has run.</returns>
    internal static async ValueTask ExecuteAsAdminAsync(
        string adminConnectionString,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Moves the <c>deadline</c> of every row of a table that has one into the past, as <c>postgres</c>, so that the
    /// server's clock decides the rows are expired and a test needs no sleep.
    /// </summary>
    /// <param name="adminConnectionString">The connection string of the user that runs the update.</param>
    /// <param name="schemaName">The name of the provider's schema.</param>
    /// <param name="table">The name of the table.</param>
    /// <param name="cancellationToken">A token that cancels the update.</param>
    /// <returns>A task that completes when the rows are expired.</returns>
    internal static ValueTask ExpireRowsAsync(
        string adminConnectionString,
        string schemaName,
        string table,
        CancellationToken cancellationToken
    )
    {
        var sql =
            $"UPDATE \"{schemaName}\".{table} SET deadline = clock_timestamp() - interval '1 second' "
            + "WHERE deadline IS NOT NULL";

        return ExecuteAsAdminAsync(adminConnectionString, sql, cancellationToken);
    }

    /// <summary>
    /// Runs one command on a server through a connection of its own and returns its first value.
    /// </summary>
    /// <param name="connectionString">The connection string of the user that runs the command.</param>
    /// <param name="sql">The text of the command.</param>
    /// <param name="cancellationToken">A token that cancels the command.</param>
    /// <returns>The first column of the first row, or <see langword="null"/>.</returns>
    internal static async ValueTask<object?> ScalarAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    /// <summary>
    /// Creates a server whose data directory is in memory: it still runs with <c>fsync</c> on when
    /// <paramref name="durable"/> is true, which the probe checks, but each commit's flush costs a memory write instead
    /// of a disk write, so the suites' long runs of single commits fit their times to live. A test that restarts or
    /// fails a server over needs its data on disk and starts a server of its own.
    /// </summary>
    /// <param name="image">The image of the server.</param>
    /// <param name="dataPath">The image's data volume, which the in-memory mount replaces.</param>
    /// <param name="durable">Whether the server runs with <see cref="PgImages.DurableCommand"/>.</param>
    /// <returns>The container, not yet started.</returns>
    private static PostgreSqlContainer CreateContainer(string image, string dataPath, bool durable)
    {
        var builder = new PostgreSqlBuilder(image).WithDatabase(Database).WithTmpfsMount(dataPath);
        if (durable)
        {
            builder = builder.WithCommand([.. PgImages.DurableCommand]);
        }

        return builder.Build();
    }

    private static async ValueTask CreateRoleAsync(
        string adminConnectionString,
        CancellationToken cancellationToken
    )
    {
        await ExecuteAsAdminAsync(
            adminConnectionString,
            $"CREATE ROLE {Role} LOGIN PASSWORD '{RolePassword}'",
            cancellationToken
        );
        await ExecuteAsAdminAsync(
            adminConnectionString,
            $"GRANT CREATE ON DATABASE {Database} TO {Role}",
            cancellationToken
        );
    }

    /// <summary>
    /// Gets the connection string of PostgreSQL 19 as <see cref="Role"/>, empty until it is started.
    /// </summary>
    public string PostgreSql19 { get; private set; } = "";

    /// <summary>
    /// Gets the connection string of PostgreSQL 15 as <see cref="Role"/>, empty until it is started.
    /// </summary>
    public string PostgreSql15 { get; private set; } = "";

    /// <summary>
    /// Gets the connection string of PostgreSQL 19 as <c>postgres</c>, empty until it is started.
    /// </summary>
    public string Admin19 { get; private set; } = "";

    /// <summary>
    /// Gets the connection string of PostgreSQL 15 as <c>postgres</c>, empty until it is started.
    /// </summary>
    public string Admin15 { get; private set; } = "";

    /// <summary>
    /// Gets the connection string, as <c>postgres</c>, of the PostgreSQL 19 server that runs without
    /// <see cref="PgImages.DurableCommand"/>, empty until it is started.
    /// </summary>
    public string Unsafe19 { get; private set; } = "";

    private PostgreSqlContainer? Container19 { get; set; }

    private PostgreSqlContainer? Container15 { get; set; }

    private PostgreSqlContainer? UnsafeContainer19 { get; set; }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        var container19 = CreateContainer(PgImages.Image19, PgImages.DataPath19, durable: true);
        var container15 = CreateContainer(PgImages.Image15, PgImages.DataPath15, durable: true);
        var unsafeContainer19 = CreateContainer(
            PgImages.Image19,
            PgImages.DataPath19,
            durable: false
        );
        Container19 = container19;
        Container15 = container15;
        UnsafeContainer19 = unsafeContainer19;

        try
        {
            var start19 = container19.StartAsync(CancellationToken.None);
            var start15 = container15.StartAsync(CancellationToken.None);
            var startUnsafe19 = unsafeContainer19.StartAsync(CancellationToken.None);
            await Task.WhenAll(start19, start15, startUnsafe19);

            var admin19 = container19.GetConnectionString();
            var admin15 = container15.GetConnectionString();
            await CreateRoleAsync(admin19, CancellationToken.None);
            await CreateRoleAsync(admin15, CancellationToken.None);

            Admin19 = admin19;
            Admin15 = admin15;
            Unsafe19 = unsafeContainer19.GetConnectionString();
            PostgreSql19 = AsRole(admin19, Role, RolePassword);
            PostgreSql15 = AsRole(admin15, Role, RolePassword);
        }
        catch (Exception exception)
        {
            await DisposeContainersAsync(exception);
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => DisposeContainersAsync(null);

    /// <summary>
    /// Disposes each container that the start created, each one even when another fails to dispose or runs out of
    /// time.
    /// </summary>
    /// <param name="failure">The failure of the start that the disposal follows, or null when there is none.</param>
    /// <returns>A task that completes when each created container is disposed.</returns>
    private async ValueTask DisposeContainersAsync(Exception? failure)
    {
        PostgreSqlContainer?[] containers = [Container19, Container15, UnsafeContainer19];
        Container19 = null;
        Container15 = null;
        UnsafeContainer19 = null;
        var created = containers.OfType<PostgreSqlContainer>();

        await PgDisposal.DisposeEachAsync(created, failure, TimeProvider.System);
    }
}
