// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Tests.Faults;

/// <summary>
/// Helpers that the failover and restart tests of the providers share.
/// </summary>
// The Consul and etcd test projects compile this one source, so a fix to a wait or a repair reaches both.
internal static class FaultSupport
{
    /// <summary>
    /// Gets how long a test waits for a server to answer again, 60 seconds: room for a server that starts again on a
    /// machine that other test runs load.
    /// </summary>
    private static TimeSpan WaitLimit { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets how long a test pauses between two tries of a call that failed as unavailable.
    /// </summary>
    private static TimeSpan RetryPause { get; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Creates a keyspace with a unique id, so that no other test sees its keys.
    /// </summary>
    /// <returns>The keyspace.</returns>
    public static Keyspace CreateKeyspace()
    {
        var id = Guid.NewGuid();
        return new Keyspace("fault", id);
    }

    /// <summary>
    /// Gets a primitive service of the provider, failing the test when the provider offers none.
    /// </summary>
    /// <typeparam name="TService">The service interface to get.</typeparam>
    /// <param name="provider">The provider that offers the service.</param>
    /// <returns>The service.</returns>
    public static TService GetService<TService>(ICoordinationProvider provider)
        where TService : class
    {
        var service = provider.GetPrimitiveService(typeof(TService)) as TService;
        Assert.NotNull(service);

        return service;
    }

    /// <summary>
    /// Repeats a call until it stops failing as unavailable, which is how a client sees a cluster that is electing a
    /// leader or a server that is starting, and fails the test when a failure isn't unavailable or the call fails for
    /// too long.
    /// </summary>
    /// <typeparam name="T">The type of the call's result.</typeparam>
    /// <param name="call">The call to repeat.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The result of the call that succeeded.</returns>
    public static ValueTask<T> WaitUntilAnsweredAsync<T>(
        Func<CancellationToken, ValueTask<T>> call,
        CancellationToken cancellationToken
    ) => WaitUntilAnsweredAsync(call, TimeProvider.System, cancellationToken);

    /// <summary>
    /// Repeats a call until it stops failing as unavailable, measuring how long it fails and pausing between its tries
    /// on a clock, and fails the test when a failure isn't unavailable or the call fails for too long.
    /// </summary>
    /// <typeparam name="T">The type of the call's result.</typeparam>
    /// <param name="call">The call to repeat.</param>
    /// <param name="time">The clock that measures the wait and times its pauses.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The result of the call that succeeded.</returns>
    public static async ValueTask<T> WaitUntilAnsweredAsync<T>(
        Func<CancellationToken, ValueTask<T>> call,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var started = time.GetTimestamp();
        while (true)
        {
            try
            {
                return await call(cancellationToken);
            }
            catch (CoordinationException exception)
            {
                Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
                var elapsed = time.GetElapsedTime(started);
                Assert.True(
                    elapsed < WaitLimit,
                    $"The cluster did not answer within {WaitLimit}: {exception.Message}"
                );
                await Task.Delay(RetryPause, time, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Runs work while a fault lasts, then the repair that ends the fault, whether the work succeeds or fails. The
    /// repair runs on a token of its own, bounded by how long a test waits for a server to answer again, so a canceled
    /// test still repairs, and it hides no failure: when the work and the repair both fail, both are thrown, the work's
    /// failure first.
    /// </summary>
    /// <typeparam name="T">The type of the work's result.</typeparam>
    /// <param name="work">The work to run while the fault lasts.</param>
    /// <param name="repair">The repair that ends the fault.</param>
    /// <param name="cancellationToken">The token that cancels the work.</param>
    /// <returns>The work's result, once the repair is done.</returns>
    /// <exception cref="AggregateException">
    /// The work and the repair failed: it holds the work's failure, then the repair's.
    /// </exception>
    public static async ValueTask<T> RunThenRepairAsync<T>(
        Func<CancellationToken, ValueTask<T>> work,
        Func<CancellationToken, ValueTask> repair,
        CancellationToken cancellationToken
    )
    {
        T result;
        try
        {
            result = await work(cancellationToken);
        }
        catch (Exception failure)
        {
            await RepairAsync(repair, failure);
            throw;
        }

        await RepairAsync(repair, null);
        return result;
    }

    /// <summary>
    /// Runs a repair on a token of its own, bounded by how long a test waits for a server to answer again.
    /// </summary>
    /// <param name="repair">The repair that ends the fault.</param>
    /// <param name="failure">The work's failure, or null when the work succeeded.</param>
    /// <returns>A task that completes when the repair is done.</returns>
    /// <exception cref="AggregateException">
    /// The work and the repair failed: it holds <paramref name="failure"/>, then the repair's failure.
    /// </exception>
    private static async ValueTask RepairAsync(
        Func<CancellationToken, ValueTask> repair,
        Exception? failure
    )
    {
        using var limit = new CancellationTokenSource(WaitLimit);
        try
        {
            await repair(limit.Token);
        }
        catch (Exception exception) when (failure is not null)
        {
            throw new AggregateException(failure, exception);
        }
    }
}
