// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Watches;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// Creates seams to Consul, and the stores over them, whose answers a test scripts, for the answers that a real server
/// gives only in a race or never.
/// </summary>
internal static class ConsulScriptedServers
{
    /// <summary>
    /// The most attempts of an operation that the tests set: over a scripted store, and in the settings of a provider
    /// or a loop of attempts that a test makes.
    /// </summary>
    public const int MaxAttempts = 3;

    private static Uri Address { get; } = new("http://127.0.0.1:8500/");

    /// <summary>
    /// Creates a seam to Consul over a handler the test holds.
    /// </summary>
    /// <param name="scope">The scope that disposes the seam's client with the test.</param>
    /// <param name="handler">The handler that answers and records the requests.</param>
    /// <returns>The seam.</returns>
    public static ConsulServer CreateServer(ConsulTestScope scope, ConsulScriptedHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = ConsulTransport.FromHostClient(client);
        scope.Own(transport);
        scope.Own(client);
        var settings = new ConsulSettings(Address, ConsulTestScope.KeyPrefix);

        return new ConsulServer(transport, settings);
    }

    /// <summary>
    /// Creates the store of the primitives' services over a handler the test holds, whose attempts follow each other
    /// at once.
    /// </summary>
    /// <param name="scope">The scope that disposes the seam's client with the test.</param>
    /// <param name="handler">The handler that answers and records the requests.</param>
    /// <param name="time">The clock that the deadlines are measured on.</param>
    /// <returns>The store.</returns>
    public static ConsulStore CreateStore(
        ConsulTestScope scope,
        ConsulScriptedHandler handler,
        TimeProvider time
    )
    {
        var server = CreateServer(scope, handler);
        var keys = new ConsulKeys(ConsulTestScope.KeyPrefix);
        var expiry = new ConsulExpiryIndex(keys);
        var jitter = new ZeroJitter();

        // As the provider does, the waits between attempts run on the system clock and only the deadlines on the
        // test's clock, which may be a fake one that moves only when the test moves it.
        var conflicts = new ConsulConflicts(MaxAttempts, TimeProvider.System, jitter);

        return new ConsulStore
        {
            Server = server,
            Keys = keys,
            Expiry = expiry,
            Time = time,
            Conflicts = conflicts,
        };
    }

    /// <summary>
    /// Creates what the watches share over a store, whose pauses take no time and whose failures go to no log.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <returns>What the watches share.</returns>
    public static ConsulWatches CreateWatches(ConsulStore store)
    {
        var pauses = new ImmediateTimeProvider();
        var logger = NullLogger<ConsulWatches>.Instance;

        return new ConsulWatches(store, pauses, logger);
    }

    /// <summary>
    /// Draws no delay, so a test's repeated attempts follow each other at once.
    /// </summary>
    private sealed class ZeroJitter : IConsulJitter
    {
        /// <inheritdoc />
        public TimeSpan Next(TimeSpan ceiling) => TimeSpan.Zero;
    }
}
