// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// Disposes the containers and the networks of the test servers, each one even when another fails to dispose.
/// </summary>
internal static class ConsulDisposal
{
    /// <summary>
    /// Disposes each disposable in order, each one even when one before it fails, and hides no failure.
    /// </summary>
    /// <param name="disposables">The disposables.</param>
    /// <param name="failure">
    /// The failure that the disposal follows, such as a failed start, or null when there is none. When no disposal
    /// fails, the method returns, and the caller rethrows it.
    /// </param>
    /// <returns>A task that completes when each disposable is disposed.</returns>
    /// <exception cref="AggregateException">
    /// A disposal failed: it holds <paramref name="failure"/> first, when there is one, and then each failed
    /// disposal's exception.
    /// </exception>
    public static async ValueTask DisposeEachAsync(
        IEnumerable<IAsyncDisposable> disposables,
        Exception? failure
    )
    {
        List<Exception>? failures = null;
        foreach (var disposable in disposables)
        {
            try
            {
                await disposable.DisposeAsync();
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
