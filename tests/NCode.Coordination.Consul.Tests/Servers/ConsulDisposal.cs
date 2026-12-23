// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

// The etcd, Consul, PostgreSQL and RESP test projects each keep a copy of this helper and of its 60-second bound, since
// they share no test-support project: change all four together.
/// <summary>
/// Disposes the containers and the networks of the test servers, each one even when another fails to dispose.
/// </summary>
internal static class ConsulDisposal
{
    /// <summary>
    /// Gets how long one disposal may run before it fails as timed out, 60 seconds: long enough for a loaded machine
    /// to stop a container, short enough that a Docker daemon that stops answering fails the run instead of holding
    /// it open.
    /// </summary>
    public static TimeSpan DisposalTimeout { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Disposes each disposable in order, each one even when one before it fails, and hides no failure.
    /// </summary>
    /// <param name="disposables">The disposables.</param>
    /// <param name="failure">
    /// The failure that the disposal follows, such as a failed start, or null when there is none. When no disposal
    /// fails, the method returns, and the caller rethrows it.
    /// </param>
    /// <param name="timeProvider">The clock that times each disposal against <see cref="DisposalTimeout"/>.</param>
    /// <returns>A task that completes when each disposable is disposed.</returns>
    /// <exception cref="AggregateException">
    /// A disposal failed or ran for <see cref="DisposalTimeout"/>: it holds <paramref name="failure"/> first, when
    /// there is one, and then each failed disposal's exception, a <see cref="TimeoutException"/> for one that ran out
    /// of time.
    /// </exception>
    public static async ValueTask DisposeEachAsync(
        IEnumerable<IAsyncDisposable> disposables,
        Exception? failure,
        TimeProvider timeProvider
    )
    {
        List<Exception>? failures = null;
        foreach (var disposable in disposables)
        {
            try
            {
                var disposal = disposable.DisposeAsync().AsTask();
                await disposal.WaitAsync(DisposalTimeout, timeProvider);
            }
            catch (Exception exception)
            {
                failures ??= [];
                failures.Add(exception);
            }
        }

        if (failures is null)
        {
            return;
        }

        if (failure is not null)
        {
            failures.Insert(0, failure);
        }

        throw new AggregateException(failures);
    }
}
