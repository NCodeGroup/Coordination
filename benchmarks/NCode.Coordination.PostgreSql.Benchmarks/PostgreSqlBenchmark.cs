// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Benchmarks;
using NCode.Coordination.PostgreSql.Tests.Servers;
using Testcontainers.PostgreSql;

namespace NCode.Coordination.PostgreSql.Benchmarks;

/// <summary>
/// The PostgreSQL provider's benchmark: the harness's workloads against PostgreSQL 19 and PostgreSQL 15, each started
/// in Docker unless its connection string is given.
/// </summary>
internal static class PostgreSqlBenchmark
{
    /// <summary>
    /// The name of the connection string flag's value in the help of each server.
    /// </summary>
    private const string ConnectionStringValue = "connection-string";

    /// <summary>
    /// The name of the database that each started server creates and the benchmark uses.
    /// </summary>
    private const string Database = "postgres";

    /// <summary>
    /// Gets the benchmark's description for the harness: its project, its servers and its workloads.
    /// </summary>
    public static BenchmarkProvider Provider { get; } =
        new(
            "benchmarks/NCode.Coordination.PostgreSql.Benchmarks",
            "Runs each workload against PostgreSQL 19, then PostgreSQL 15, each started in Docker unless its connection string is given.",
            [
                new BenchmarkServerDefinition(
                    "postgresql-19",
                    ConnectionStringValue,
                    "a running PostgreSQL 19 to use instead of starting one",
                    (connectionString, cancellationToken) =>
                        StartAsync(
                            connectionString,
                            PgImages.Image19,
                            PgImages.DataPath19,
                            cancellationToken
                        )
                ),
                new BenchmarkServerDefinition(
                    "postgresql-15",
                    ConnectionStringValue,
                    "a running PostgreSQL 15 to use instead of starting one",
                    (connectionString, cancellationToken) =>
                        StartAsync(
                            connectionString,
                            PgImages.Image15,
                            PgImages.DataPath15,
                            cancellationToken
                        )
                ),
            ],
            [
                BenchmarkWorkloadNames.Occurrence,
                BenchmarkWorkloadNames.RecordSwap,
                BenchmarkWorkloadNames.RecordSwapSpread,
                BenchmarkWorkloadNames.Counter,
                BenchmarkWorkloadNames.Lease,
                BenchmarkWorkloadNames.Notification,
                BenchmarkWorkloadNames.RecordWatch,
                BenchmarkWorkloadNames.RecordWatchSpread,
            ]
        );

    /// <summary>
    /// Connects to the running server with the connection string given, or starts a container that runs the server's
    /// image with durable settings and its data directory in memory, and waits until the server accepts connections.
    /// </summary>
    /// <param name="connectionString">The connection string of a running server, or <see langword="null"/> to start one.</param>
    /// <param name="image">The image of the server.</param>
    /// <param name="dataPath">The image's data volume, which the in-memory mount replaces.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The server, whose resource is the container this method started, if any.</returns>
    private static async ValueTask<BenchmarkServer> StartAsync(
        string? connectionString,
        string image,
        string dataPath,
        CancellationToken cancellationToken
    )
    {
        if (connectionString is not null)
        {
            return CreateServer(connectionString, null);
        }

        var container = new PostgreSqlBuilder(image)
            .WithDatabase(Database)
            .WithTmpfsMount(dataPath)
            .WithCommand([.. PgImages.DurableCommand])
            .Build();
        try
        {
            await container.StartAsync(cancellationToken);
            var address = container.GetConnectionString();
            return CreateServer(address, container);
        }
        catch
        {
            await container.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Describes a server for the harness: the provider registered against the connection string, with the standalone
    /// profile, and bound.
    /// </summary>
    /// <param name="connectionString">The connection string of the server.</param>
    /// <param name="resource">What the run disposes once it ends, or <see langword="null"/> for a running server.</param>
    /// <returns>The server.</returns>
    private static BenchmarkServer CreateServer(
        string connectionString,
        IAsyncDisposable? resource
    ) =>
        new(
            coordination =>
                coordination
                    .AddPostgreSqlProvider(options =>
                    {
                        options.ConnectionString = connectionString;
                        options.Profile = PostgreSqlProfiles.Standalone;
                    })
                    .Bind(
                        new ProviderBinding(PostgreSqlCoordinationBuilderExtensions.ProviderName)
                    ),
            resource
        );
}
