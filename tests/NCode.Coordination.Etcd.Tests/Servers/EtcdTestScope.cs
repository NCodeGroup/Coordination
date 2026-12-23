// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Ownership;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tallies;
using NCode.Coordination.Etcd.Watches;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// What the etcd test classes share: the prefix of the keys they write, new keys under it, the user of the member with
/// authentication, and the disposables a test class creates, which it disposes with the class.
/// </summary>
internal sealed class EtcdTestScope : IDisposable
{
    /// <summary>
    /// The prefix of every key that the tests write, which the role of <see cref="User"/> may read and write.
    /// </summary>
    public const string KeyPrefix = EtcdKeys.DefaultPrefix;

    /// <summary>
    /// Gets the user of the member with authentication.
    /// </summary>
    public static EtcdCredentials User { get; } = new(EtcdCluster.UserName, EtcdCluster.Password);

    /// <summary>
    /// Creates the loop over the attempts of a service under test: one attempt, whose delays wait on a fake clock that
    /// starts at a fixed time.
    /// </summary>
    /// <returns>The loop.</returns>
    public static EtcdConflicts CreateConflicts()
    {
        var start = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        var time = new FakeTimeProvider(start);
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, time, jitter);
    }

    /// <summary>
    /// Creates the key encoding of a service under test, under <see cref="KeyPrefix"/>.
    /// </summary>
    /// <returns>The key encoding.</returns>
    public static EtcdKeys CreateKeys() => new(KeyPrefix);

    /// <summary>
    /// Creates the watches of a service under test over a seam, on the system clock, with a logger that drops every
    /// entry.
    /// </summary>
    /// <param name="server">The seam that the watches read.</param>
    /// <returns>The watches.</returns>
    public static EtcdWatches CreateWatches(EtcdServer server) =>
        new(server, TimeProvider.System, NullLogger<EtcdWatches>.Instance);

    /// <summary>
    /// Creates the store of the counters or sequences of a service under test, whose turns are timed on the system
    /// clock and log nothing.
    /// </summary>
    /// <param name="server">The seam that the store writes to.</param>
    /// <param name="leases">The lease layer over the seam.</param>
    /// <param name="conflicts">The loop over the store's attempts.</param>
    /// <returns>The store.</returns>
    public static EtcdTallyStore CreateTallyStore(
        EtcdServer server,
        EtcdLeases leases,
        EtcdConflicts conflicts
    )
    {
        var tokens = new EtcdRandomTokens();
        var turns = new EtcdTurns(
            server,
            leases,
            conflicts,
            tokens,
            TimeProvider.System,
            NullLogger<EtcdTurns>.Instance
        );

        return new EtcdTallyStore(server, leases, conflicts, turns);
    }

    /// <summary>
    /// Creates the counters or sequences of a service under test.
    /// </summary>
    /// <param name="server">The seam that they are kept in.</param>
    /// <param name="leases">The lease layer over the seam.</param>
    /// <param name="conflicts">The loop over the attempts of a write.</param>
    /// <param name="kind">The primitive whose counts they hold.</param>
    /// <param name="maxRequestBytes">The most bytes of keys and values that a request may carry.</param>
    /// <returns>The counters or sequences.</returns>
    public static EtcdTallies CreateTallies(
        EtcdServer server,
        EtcdLeases leases,
        EtcdConflicts conflicts,
        EtcdTallyKind kind,
        long maxRequestBytes = EtcdSettings.DefaultMaxRequestBytes
    )
    {
        var store = CreateTallyStore(server, leases, conflicts);
        var keys = CreateKeys();

        return new EtcdTallies(store, keys, kind, maxRequestBytes);
    }

    /// <summary>
    /// Gets the disposables that the scope disposes, in the order it took them.
    /// </summary>
    private List<IDisposable> Owned { get; } = [];

    /// <summary>
    /// Returns a key that no other test writes.
    /// </summary>
    /// <param name="area">The segment after the prefix that groups the keys of one kind of test.</param>
    /// <returns>
    /// The prefix, the area and a new GUID's 32 hex digits, each followed by "/", as UTF-8.
    /// </returns>
    public static byte[] NewKey(string area)
    {
        var id = Guid.NewGuid().ToString("N");
        var name = $"{KeyPrefix}{area}/{id}/";

        return Encoding.UTF8.GetBytes(name);
    }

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
    /// Creates the grants layer of a service under test, over a seam whose script holds no answer, which the scope
    /// disposes.
    /// </summary>
    /// <returns>The grants layer.</returns>
    public EtcdGrants CreateGrants()
    {
        var server = EtcdScriptedServers.Create(this);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        return new EtcdGrants(server, leases, keys, conflicts);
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
