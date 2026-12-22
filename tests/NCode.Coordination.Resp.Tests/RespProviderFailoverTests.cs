// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Resp.Tests.Conformance;
using NCode.Coordination.Resp.Tests.Servers;

namespace NCode.Coordination.Resp.Tests;

/// <summary>
/// Proves what a RESP provider keeps and loses when a replica is promoted while its primary still takes writes, each
/// test failing over servers of its own.
/// </summary>
public sealed class RespProviderFailoverTests
{
    /// <summary>
    /// The name of the keyspaces that the tests create, which tells their keys apart from other tests'.
    /// </summary>
    private const string KeyspaceName = "failover";

    /// <summary>
    /// The client option that has StackExchange.Redis check every server's role each second, so it finds a promoted
    /// Valkey replica with no Sentinel to announce it.
    /// </summary>
    private const string RoleCheckOption = ",configCheckSeconds=1";

    /// <summary>
    /// The name of the record, and the payload of the message, that the old primary takes after the promotion.
    /// </summary>
    private const string LostName = "lost";

    /// <summary>
    /// The number of failovers a test runs, each on servers of its own, until one has the old primary take the writes
    /// made after the promotion before it learns of the promotion.
    /// </summary>
    private const int FailoverAttempts = 3;

    /// <summary>
    /// Runs failovers, each on servers of its own, until one has the old primary take the writes made after the
    /// promotion, writes each that didn't to the test's output, and fails the test when none does within
    /// <see cref="FailoverAttempts"/>.
    /// </summary>
    /// <param name="attempt">
    /// Runs the failover of a round, numbered from 0, and its checks: false when the old primary learned of the
    /// promotion before it took the writes made after it, so it sent them on to the new primary, which kept them.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>A task whose result is the round, numbered from 0, whose checks passed.</returns>
    private static async ValueTask<int> AssertAcrossFailoversAsync(
        Func<int, CancellationToken, ValueTask<bool>> attempt,
        CancellationToken cancellationToken
    )
    {
        var round = 0;
        while (!await attempt(round, cancellationToken))
        {
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"Round {round}: the old primary learned of the promotion before it took the writes made after it, which survived."
            );
            round++;
            Assert.True(
                round < FailoverAttempts,
                $"In each of {FailoverAttempts} failovers, the old primary learned of the promotion before it took the writes made after it."
            );
        }

        return round;
    }

    /// <summary>
    /// Goes on right after the promotion, so the old primary may take the writes made after it before it learns of it.
    /// </summary>
    /// <param name="server">The primary and its replica.</param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>A task that has completed.</returns>
    private static ValueTask GoOnAsync(
        IRespFailoverServer server,
        CancellationToken cancellationToken
    ) => ValueTask.CompletedTask;

    /// <summary>
    /// Waits after the promotion until the old primary reports that it serves no slots, so it has learned of the
    /// promotion before it takes the writes made after it, as it does on a loaded runner.
    /// </summary>
    /// <param name="server">The primary and its replica.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>A task that completes once the old primary serves no slots.</returns>
    private static ValueTask AwaitDemotionAsync(
        IRespFailoverServer server,
        CancellationToken cancellationToken
    ) => server.DemotePrimaryAsync(cancellationToken);

    /// <summary>
    /// Reads whether the record that the old primary took after the promotion survived the failover, which tells that
    /// the old primary had learned of the promotion and sent the write on to the new primary.
    /// </summary>
    /// <param name="records">The record service to read through.</param>
    /// <param name="lostKey">The key of the record.</param>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>A task whose result is true when the record survived.</returns>
    private static async ValueTask<bool> SurvivedAsync(
        IRecordService records,
        CoordinationKey lostKey,
        CancellationToken cancellationToken
    )
    {
        var survived = false;
        await RespTestSupport.WaitUntilAnsweredAsync(
            async ct =>
            {
                var read = await records.ReadAsync(lostKey, null, ct);
                survived = read is not null;
            },
            cancellationToken
        );

        return survived;
    }

    /// <summary>
    /// Promotes a replica while the provider writes and checks that the write the old primary took after the promotion
    /// is the only one lost.
    /// </summary>
    /// <param name="start">The function that starts the primary and its replica.</param>
    /// <param name="profile">The profile of the provider that writes.</param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>
    /// A task whose result is true when the checks pass, or false when the old primary learned of the promotion before
    /// it took the write made after it, so the write survived.
    /// </returns>
    private static async ValueTask<bool> TryWritesAcrossAFailoverAsync(
        Func<CancellationToken, ValueTask<IRespFailoverServer>> start,
        RespProfile profile,
        CancellationToken cancellationToken
    )
    {
        await using var server = await start(cancellationToken);
        var endpoint = server.Endpoint + RoleCheckOption;
        var target = await RespConformance.CreateTargetAsync(endpoint, profile, cancellationToken);
        await using var disposal = Assert.IsType<RespProvider>(target.Provider);
        var records = RespTestSupport.GetService<IRecordService>(target.Provider);
        var keyspace = RespTestSupport.CreateKeyspace(KeyspaceName);
        var value = "v"u8.ToArray();
        var beforeKey = keyspace.CreateKey("before");
        var lostKey = keyspace.CreateKey(LostName);
        var afterKey = keyspace.CreateKey("after");

        var before = await records.CreateAsync(
            beforeKey,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        Assert.True(before.IsWritten);
        await server.WaitForReplicaAsync(cancellationToken);
        await server.PromoteReplicaAsync(cancellationToken);
        var lost = await records.CreateAsync(
            lostKey,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        Assert.True(lost.IsWritten);
        await server.DemotePrimaryAsync(cancellationToken);
        await RespTestSupport.WaitUntilAnsweredAsync(
            async ct =>
                await records.CreateAsync(afterKey, value, RecordLifetime.Persistent, null, ct),
            cancellationToken
        );

        var beforeRead = await records.ReadAsync(beforeKey, null, cancellationToken);
        var lostRead = await records.ReadAsync(lostKey, null, cancellationToken);
        var afterRead = await records.ReadAsync(afterKey, null, cancellationToken);
        Assert.NotNull(beforeRead);
        Assert.NotNull(afterRead);

        return lostRead is null;
    }

    /// <summary>
    /// Promotes a replica while a subscription and a record watch read what the old primary takes, and checks that each
    /// resyncs when the failover takes its numbers back and then delivers later messages and changes.
    /// </summary>
    /// <param name="start">The function that starts the primary and its replica.</param>
    /// <param name="profile">The profile of the provider that subscribes.</param>
    /// <param name="afterPromotion">
    /// What the run does after the promotion, before the old primary takes the writes made after it.
    /// </param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>
    /// A task whose result is true when the checks pass, or false when the old primary learned of the promotion before
    /// it took the writes made after it, so no number went back.
    /// </returns>
    private static async ValueTask<bool> TrySubscriptionsAcrossAFailoverAsync(
        Func<CancellationToken, ValueTask<IRespFailoverServer>> start,
        RespProfile profile,
        Func<IRespFailoverServer, CancellationToken, ValueTask> afterPromotion,
        CancellationToken cancellationToken
    )
    {
        await using var server = await start(cancellationToken);
        var endpoint = server.Endpoint + RoleCheckOption;
        var target = await RespConformance.CreateTargetAsync(endpoint, profile, cancellationToken);
        await using var disposal = Assert.IsType<RespProvider>(target.Provider);
        var notifications = RespTestSupport.GetService<INotificationService>(target.Provider);
        var records = RespTestSupport.GetService<IRecordService>(target.Provider);
        var watches = RespTestSupport.GetService<IRecordWatchService>(target.Provider);
        var keyspace = RespTestSupport.CreateKeyspace(KeyspaceName);
        var value = "v"u8.ToArray();
        var topic = keyspace.CreateKey(RespTestSupport.TopicName);
        var prefix = keyspace.CreateKey(RespTestSupport.WatchedName);

        var messages = notifications.SubscribeAsync(topic, null, cancellationToken);
        await using var messageEnumerator = messages.GetAsyncEnumerator(cancellationToken);
        var changes = watches.WatchPrefixAsync(prefix, null, null, cancellationToken);
        await using var changeEnumerator = changes.GetAsyncEnumerator(cancellationToken);

        var messageStart = await RespTestSupport.NextAsync(messageEnumerator, cancellationToken);
        Assert.True(messageStart.IsResync);
        var changeStart = await RespTestSupport.NextAsync(changeEnumerator, cancellationToken);
        Assert.True(changeStart.IsResync);

        await server.WaitForReplicaAsync(cancellationToken);
        await server.PromoteReplicaAsync(cancellationToken);
        await afterPromotion(server, cancellationToken);

        var lostPayload = Encoding.UTF8.GetBytes(LostName);
        await notifications.PublishAsync(topic, lostPayload, null, cancellationToken);
        var lostKey = keyspace.CreateKey(RespTestSupport.WatchedName, LostName);
        await records.CreateAsync(
            lostKey,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );

        var lostMessage = await RespTestSupport.NextAsync(messageEnumerator, cancellationToken);
        Assert.Equal(NotificationKind.Message, lostMessage.Kind);
        var lostChange = await RespTestSupport.NextAsync(changeEnumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Written, lostChange.Kind);
        await server.DemotePrimaryAsync(cancellationToken);

        // The message went to the old primary before the record did, so a record that survived tells that the old
        // primary had learned of the promotion before the message too, and no number went back.
        if (await SurvivedAsync(records, lostKey, cancellationToken))
        {
            return false;
        }

        await RespTestSupport.AssertTopicResyncsThenDeliversAsync(
            notifications,
            topic,
            messageEnumerator,
            cancellationToken
        );
        await RespTestSupport.AssertWatchResyncsThenDeliversAsync(
            records,
            keyspace,
            changeEnumerator,
            cancellationToken
        );

        return true;
    }

    #region CreateAsync Tests

    [RespServerFact]
    public async Task CreateAsync_WhenValkeyFailsOverWhileThePrimaryTakesWrites_LosesOnlyTheWritesAfterThePromotion() =>
        await AssertAcrossFailoversAsync(
            (_, cancellationToken) =>
                TryWritesAcrossAFailoverAsync(
                    RespValkeyFailoverServer.StartAsync,
                    RespProfiles.Valkey,
                    cancellationToken
                ),
            TestContext.Current.CancellationToken
        );

    [RespServerFact]
    public async Task CreateAsync_WhenGarnetFailsOverWhileThePrimaryTakesWrites_LosesOnlyTheWritesAfterThePromotion() =>
        await AssertAcrossFailoversAsync(
            (_, cancellationToken) =>
                TryWritesAcrossAFailoverAsync(
                    RespGarnetFailoverServer.StartAsync,
                    RespProfiles.Garnet,
                    cancellationToken
                ),
            TestContext.Current.CancellationToken
        );

    #endregion

    #region SubscribeAsync Tests

    [RespServerFact]
    public async Task SubscribeAsync_WhenValkeyFailsOverAndNumbersGoBack_ResyncsAndDeliversLaterChanges() =>
        await AssertAcrossFailoversAsync(
            (_, cancellationToken) =>
                TrySubscriptionsAcrossAFailoverAsync(
                    RespValkeyFailoverServer.StartAsync,
                    RespProfiles.Valkey,
                    GoOnAsync,
                    cancellationToken
                ),
            TestContext.Current.CancellationToken
        );

    [RespServerFact]
    public async Task SubscribeAsync_WhenGarnetFailsOverAndNumbersGoBack_ResyncsAndDeliversLaterChanges() =>
        await AssertAcrossFailoversAsync(
            (_, cancellationToken) =>
                TrySubscriptionsAcrossAFailoverAsync(
                    RespGarnetFailoverServer.StartAsync,
                    RespProfiles.Garnet,
                    GoOnAsync,
                    cancellationToken
                ),
            TestContext.Current.CancellationToken
        );

    [RespServerFact]
    public async Task SubscribeAsync_WhenTheOldGarnetPrimaryLearnsOfThePromotionFirst_FailsOverAgainUntilNumbersGoBack()
    {
        var passed = await AssertAcrossFailoversAsync(
            (round, cancellationToken) =>
                TrySubscriptionsAcrossAFailoverAsync(
                    RespGarnetFailoverServer.StartAsync,
                    RespProfiles.Garnet,
                    round == 0 ? AwaitDemotionAsync : GoOnAsync,
                    cancellationToken
                ),
            TestContext.Current.CancellationToken
        );

        Assert.True(
            passed > 0,
            "The first failover, which waited until the old primary learned of the promotion, lost its writes."
        );
    }

    #endregion
}
