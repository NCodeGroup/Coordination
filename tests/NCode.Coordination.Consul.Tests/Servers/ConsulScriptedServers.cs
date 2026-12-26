// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Consul.Counters;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Notifications;
using NCode.Coordination.Consul.Sequences;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tallies;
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
    /// <param name="requestTimeout">The time a request may take, or null for the default.</param>
    /// <returns>The seam.</returns>
    public static ConsulServer CreateServer(
        ConsulTestScope scope,
        ConsulScriptedHandler handler,
        TimeSpan? requestTimeout = null
    )
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = ConsulTransport.FromHostClient(client);
        scope.Own(transport);
        scope.Own(client);
        var settings = new ConsulSettings(Address, ConsulTestScope.KeyPrefix)
        {
            RequestTimeout = requestTimeout ?? ConsulSettings.DefaultRequestTimeout,
        };

        return new ConsulServer(transport, settings);
    }

    /// <summary>
    /// Creates the store of the primitives' services over a handler the test holds, whose attempts follow each other
    /// at once.
    /// </summary>
    /// <param name="scope">The scope that disposes the seam's client with the test.</param>
    /// <param name="handler">The handler that answers and records the requests.</param>
    /// <param name="time">The clock that the deadlines are measured on.</param>
    /// <param name="maxAttempts">The most attempts of an operation.</param>
    /// <param name="requestTimeout">The time a request may take, or null for the default.</param>
    /// <returns>The store.</returns>
    public static ConsulStore CreateStore(
        ConsulTestScope scope,
        ConsulScriptedHandler handler,
        TimeProvider time,
        int maxAttempts = MaxAttempts,
        TimeSpan? requestTimeout = null
    )
    {
        var server = CreateServer(scope, handler, requestTimeout);
        var keys = new ConsulKeys(ConsulTestScope.KeyPrefix);
        var expiry = new ConsulExpiryIndex(keys);
        var jitter = new ZeroJitter();

        // As the provider does, the waits between attempts run on the system clock and only the deadlines on the
        // test's clock, which may be a fake one that moves only when the test moves it.
        var conflicts = new ConsulConflicts(maxAttempts, TimeProvider.System, jitter);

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
    /// Creates the turns that a store's calls take, which a store of the scripted attempts never takes, with a wait
    /// for a turn bounded on the system clock, as the provider bounds it.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <returns>The turns.</returns>
    public static ConsulTurns CreateTurns(ConsulStore store) =>
        new(store, TimeProvider.System, NullLogger<ConsulTurns>.Instance);

    /// <summary>
    /// Creates the front end that groups the increments of counters over a store.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <returns>The front end.</returns>
    public static ConsulTallies<CounterIncrement[], CounterBatchResult> CreateCounterTallies(
        ConsulStore store
    )
    {
        var turns = CreateTurns(store);
        var runner = new ConsulCounterRunner(store, turns);

        return new ConsulTallies<CounterIncrement[], CounterBatchResult>(
            runner,
            ConsulCounterRunner.MaxCounters,
            int.MaxValue
        );
    }

    /// <summary>
    /// Creates the front end that groups the additions to sequences over a store.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <returns>The front end.</returns>
    public static ConsulTallies<ConsulSequenceAdd, long> CreateSequenceTallies(ConsulStore store)
    {
        var turns = CreateTurns(store);
        var runner = new ConsulSequenceRunner(store, turns);

        return new ConsulTallies<ConsulSequenceAdd, long>(
            runner,
            ConsulSequenceRunner.MaxSequences,
            int.MaxValue
        );
    }

    /// <summary>
    /// Creates the front end that groups the publishes to topics over a store.
    /// </summary>
    /// <param name="store">The store.</param>
    /// <returns>The front end.</returns>
    public static ConsulTallies<ConsulTopicPublish, bool> CreateTopicTallies(ConsulStore store)
    {
        var turns = CreateTurns(store);
        var runner = new ConsulTopicRunner(store, turns);

        var messagesPerTopic = store.Server.Settings.MessagesPerTopic;
        var topicsPerGroup = ConsulTopicRunner.TopicsPerGroup(messagesPerTopic);

        return new ConsulTallies<ConsulTopicPublish, bool>(
            runner,
            topicsPerGroup,
            messagesPerTopic
        );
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
