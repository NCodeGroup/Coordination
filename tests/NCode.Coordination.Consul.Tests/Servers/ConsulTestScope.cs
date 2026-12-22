// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.ExceptionServices;
using NCode.Coordination.Consul.Keys;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// What the Consul test classes share: the prefix of the keys they write, new keys under it, and the disposables a
/// test class creates, which it disposes with the class.
/// </summary>
internal sealed class ConsulTestScope : IDisposable
{
    /// <summary>
    /// The prefix of every key that the tests write, which the policy of the token of the server with ACLs allows.
    /// </summary>
    public const string KeyPrefix = ConsulKeys.DefaultPrefix;

    /// <summary>
    /// Returns a key that no other test writes.
    /// </summary>
    /// <param name="area">The segment after the prefix that groups the keys of one kind of test.</param>
    /// <returns>The prefix, the area and a new GUID's 32 hex digits, each followed by "/".</returns>
    public static string NewKey(string area)
    {
        var id = Guid.NewGuid().ToString("N");

        return $"{KeyPrefix}{area}/{id}/";
    }

    /// <summary>
    /// Gets the disposables that the scope disposes, in the order it took them.
    /// </summary>
    private List<IDisposable> Owned { get; } = [];

    /// <summary>
    /// Takes a disposable that the scope disposes.
    /// </summary>
    /// <typeparam name="T">The type of the disposable.</typeparam>
    /// <param name="disposable">The disposable.</param>
    /// <returns>The disposable.</returns>
    public T Own<T>(T disposable)
        where T : IDisposable
    {
        Owned.Add(disposable);

        return disposable;
    }

    /// <summary>
    /// Disposes each disposable that the scope took, in the order it took them, each one even when one before it fails,
    /// and forgets them all; then rethrows a failed disposal's exception as it was.
    /// </summary>
    /// <exception cref="AggregateException">
    /// More than one disposal failed: it holds each failed disposal's exception, in order.
    /// </exception>
    public void Dispose()
    {
        // ConsulDisposal.DisposeEachAsync disposes the servers in the same order and hides no failure either, but it
        // wraps even one failure, with the failure it follows first; a test's one failure keeps its own type here.
        List<Exception>? failures = null;
        foreach (var disposable in Owned)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception exception)
            {
                failures ??= [];
                failures.Add(exception);
            }
        }

        Owned.Clear();

        if (failures is null)
        {
            return;
        }

        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Throw(failures[0]);
        }

        throw new AggregateException(failures);
    }
}
