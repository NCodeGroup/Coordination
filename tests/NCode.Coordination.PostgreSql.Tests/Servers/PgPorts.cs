// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;

namespace NCode.Coordination.PostgreSql.Tests.Servers;

/// <summary>
/// Reserves free host ports for the test servers that publish a port as itself. The RESP tests keep a copy of this
/// class, <c>RespPorts</c>; a change to one belongs in both.
/// </summary>
internal static class PgPorts
{
    /// <summary>
    /// Gets how long a server start goes on trying freshly reserved ports, from its first try.
    /// </summary>
    public static TimeSpan StartLimit { get; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Reserves host ports that are free at the moment, for containers that publish a port as itself.
    /// </summary>
    /// <param name="count">The number of distinct ports to reserve.</param>
    /// <returns>The reserved ports.</returns>
    public static IReadOnlyList<int> Reserve(int count)
    {
        var listeners = new List<TcpListener>(count);
        try
        {
            for (var index = 0; index < count; index++)
            {
                var listener = new TcpListener(IPAddress.Any, 0);
                listeners.Add(listener);
                listener.Start();
            }

            return [.. listeners.Select(listener => ((IPEndPoint)listener.LocalEndpoint).Port)];
        }
        finally
        {
            foreach (var listener in listeners)
            {
                listener.Dispose();
            }
        }
    }

    /// <summary>
    /// Starts a server on freshly reserved host ports, and on new ones after each failed start until
    /// <see cref="StartLimit"/> has passed: Docker binds a port in its own network namespace, a virtual machine on
    /// Docker Desktop, where another process can hold or take a port that was free when it was reserved.
    /// </summary>
    /// <typeparam name="T">The type of the started server.</typeparam>
    /// <param name="count">The number of distinct ports to reserve for each try.</param>
    /// <param name="start">The start that takes the reserved ports and disposes what it built when it fails.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started server.</returns>
    /// <exception cref="AggregateException">
    /// Thrown when no try succeeded within the start limit; it holds each failure.
    /// </exception>
    public static async ValueTask<T> StartOnFreePortsAsync<T>(
        int count,
        Func<IReadOnlyList<int>, CancellationToken, ValueTask<T>> start,
        CancellationToken cancellationToken
    )
    {
        return await StartOnFreePortsAsync(count, start, TimeProvider.System, cancellationToken);
    }

    /// <summary>
    /// Starts a server on freshly reserved host ports, and on new ones after each failed start until
    /// <see cref="StartLimit"/> has passed: Docker binds a port in its own network namespace, a virtual machine on
    /// Docker Desktop, where another process can hold or take a port that was free when it was reserved.
    /// </summary>
    /// <typeparam name="T">The type of the started server.</typeparam>
    /// <param name="count">The number of distinct ports to reserve for each try.</param>
    /// <param name="start">The start that takes the reserved ports and disposes what it built when it fails.</param>
    /// <param name="timeProvider">The clock that measures the start limit.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>The started server.</returns>
    /// <exception cref="AggregateException">
    /// Thrown when no try succeeded within the start limit; it holds each failure.
    /// </exception>
    public static async ValueTask<T> StartOnFreePortsAsync<T>(
        int count,
        Func<IReadOnlyList<int>, CancellationToken, ValueTask<T>> start,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    )
    {
        var startedAt = timeProvider.GetTimestamp();
        List<Exception> failures = [];
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ports = Reserve(count);
            try
            {
                return await start(ports, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                failures.Add(exception);
            }
        } while (timeProvider.GetElapsedTime(startedAt) < StartLimit);

        throw new AggregateException(
            "The server did not start on any of the host ports reserved for it within the start limit.",
            failures
        );
    }

    /// <summary>
    /// Starts a stopped server again on the host ports it keeps, and again after each failed start until
    /// <see cref="StartLimit"/> has passed: while the server is stopped, another process in Docker's network
    /// namespace can take one of its ports for a while.
    /// </summary>
    /// <param name="start">The start of the stopped server.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the server has started again.</returns>
    /// <exception cref="AggregateException">
    /// Thrown when no try succeeded within the start limit; it holds each failure.
    /// </exception>
    public static async ValueTask StartAgainAsync(
        Func<CancellationToken, ValueTask> start,
        CancellationToken cancellationToken
    )
    {
        await StartAgainAsync(start, TimeProvider.System, cancellationToken);
    }

    /// <summary>
    /// Starts a stopped server again on the host ports it keeps, and again after each failed start until
    /// <see cref="StartLimit"/> has passed: while the server is stopped, another process in Docker's network
    /// namespace can take one of its ports for a while.
    /// </summary>
    /// <param name="start">The start of the stopped server.</param>
    /// <param name="timeProvider">The clock that measures the start limit.</param>
    /// <param name="cancellationToken">The token that cancels the start.</param>
    /// <returns>A task that completes when the server has started again.</returns>
    /// <exception cref="AggregateException">
    /// Thrown when no try succeeded within the start limit; it holds each failure.
    /// </exception>
    public static async ValueTask StartAgainAsync(
        Func<CancellationToken, ValueTask> start,
        TimeProvider timeProvider,
        CancellationToken cancellationToken
    )
    {
        var startedAt = timeProvider.GetTimestamp();
        List<Exception> failures = [];
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await start(cancellationToken);
                return;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                failures.Add(exception);
            }
        } while (timeProvider.GetElapsedTime(startedAt) < StartLimit);

        throw new AggregateException(
            "The server did not start again on its host ports within the start limit.",
            failures
        );
    }
}
