// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NCode.Coordination.Resp.Tests.Conformance;
using NCode.Coordination.Resp.Tests.Servers;

namespace NCode.Coordination.Resp.Tests;

/// <summary>
/// Proves what a RESP provider that finds its Valkey primary through Sentinel keeps, reports and resumes when the
/// Sentinels fail the primary over, each test running servers and Sentinels of its own.
/// </summary>
public sealed class RespProviderSentinelTests : IDisposable
{
    /// <summary>
    /// The name of the keyspaces that the tests create, which tells their keys apart from other tests'.
    /// </summary>
    private const string KeyspaceName = "sentinel";

    /// <summary>
    /// The payload of the message, and the name of the record, that the tests write before the failover.
    /// </summary>
    private const string BeforeName = "before";

    /// <summary>
    /// The name of the records that the tests write during the failover, numbered by attempt.
    /// </summary>
    private const string WriteName = "w";

    /// <summary>
    /// Gets how long a test waits for the provider to write again after the primary fails: the Sentinels' failover and
    /// the client's switch to the new primary, with room for a loaded machine.
    /// </summary>
    private static TimeSpan OutageLimit { get; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Gets how long a test pauses after a failed write before it writes again.
    /// </summary>
    private static TimeSpan RetryPause { get; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets the mocks of the test, each verified as the test ends.
    /// </summary>
    private MockRepository Mocks { get; } = new(MockBehavior.Strict);

    /// <inheritdoc />
    public void Dispose() => Mocks.Verify();

    /// <summary>
    /// Fails the primary over through the Sentinels while the provider writes, and checks that a record replicated
    /// before survives, that every failure is unavailable, that no write reported as unapplied is stored and that the
    /// same provider writes again.
    /// </summary>
    /// <param name="fail">Makes the primary fail, so the Sentinels fail it over.</param>
    /// <param name="cancellationToken">The token that cancels the run.</param>
    /// <returns>A task that completes when the checks pass.</returns>
    private static async ValueTask AssertWritesAcrossAFailoverAsync(
        Func<RespValkeySentinelServer, CancellationToken, ValueTask> fail,
        CancellationToken cancellationToken
    )
    {
        await using var server = await RespValkeySentinelServer.StartAsync(cancellationToken);
        var target = await RespConformance.CreateTargetAsync(
            server.Endpoint,
            RespProfiles.Valkey,
            cancellationToken
        );
        await using var disposal = Assert.IsType<RespProvider>(target.Provider);
        var records = RespTestSupport.GetService<IRecordService>(target.Provider);
        var keyspace = RespTestSupport.CreateKeyspace(KeyspaceName);
        var value = "v"u8.ToArray();
        var beforeKey = keyspace.CreateKey(BeforeName);
        var before = await records.CreateAsync(
            beforeKey,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );
        Assert.True(before.IsWritten);
        await server.WaitForReplicaAsync(cancellationToken);

        List<(CoordinationKey Key, CoordinationException Failure)> failures = [];
        var stopwatch = Stopwatch.StartNew();
        await fail(server, cancellationToken);
        CoordinationKey afterKey;
        for (var attempt = 0; ; attempt++)
        {
            Assert.True(
                stopwatch.Elapsed < OutageLimit,
                $"The provider did not write again within {OutageLimit} of the primary's failure."
            );
            var key = keyspace.CreateKey(WriteName, attempt);
            try
            {
                await records.CreateAsync(
                    key,
                    value,
                    RecordLifetime.Persistent,
                    null,
                    cancellationToken
                );
                afterKey = key;
                break;
            }
            catch (CoordinationException exception)
            {
                failures.Add((key, exception));
                await Task.Delay(RetryPause, cancellationToken);
            }
        }

        var outage = stopwatch.Elapsed;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"The provider wrote again {outage.TotalSeconds:F1} seconds after the primary failed, after {failures.Count} failed writes."
        );

        Assert.NotEmpty(failures);
        foreach (var (key, failure) in failures)
        {
            Assert.Equal(CoordinationErrorCodes.Unavailable, failure.Code);
            if (!failure.OutcomeUnknown)
            {
                var stored = await records.ReadAsync(key, null, cancellationToken);
                Assert.Null(stored);
            }
        }

        var beforeRead = await records.ReadAsync(beforeKey, null, cancellationToken);
        Assert.NotNull(beforeRead);
        var afterRead = await records.ReadAsync(afterKey, null, cancellationToken);
        Assert.NotNull(afterRead);
    }

    /// <summary>
    /// Creates the provider that the host's registration builds from a configuration string.
    /// </summary>
    /// <param name="configuration">The configuration string.</param>
    /// <param name="services">The host's services.</param>
    /// <returns>The provider, which the caller disposes.</returns>
    private ICoordinationProvider CreateRegisteredProvider(
        string configuration,
        IServiceProvider services
    )
    {
        var builder = Mocks.Create<ICoordinationBuilder>();
        Func<IServiceProvider, ICoordinationProvider>? factory = null;
        builder
            .Setup(x => x.AddProvider(It.IsAny<Func<IServiceProvider, ICoordinationProvider>>()))
            .Callback<Func<IServiceProvider, ICoordinationProvider>>(f => factory = f)
            .Returns(builder.Object)
            .Verifiable();

        builder.Object.AddRespProvider(options => options.Configuration = configuration);

        Assert.NotNull(factory);
        return factory(services);
    }

    #region CreateAsync Tests

    [RespServerFact]
    public async Task CreateAsync_WhenSentinelFailsOverAStoppedPrimary_KeepsReplicatedRecordsFailsOnlyAsUnavailableAndWritesAgain() =>
        await AssertWritesAcrossAFailoverAsync(
            (server, cancellationToken) => server.StopPrimaryAsync(cancellationToken),
            TestContext.Current.CancellationToken
        );

    #endregion

    #region SubscribeAsync Tests

    [RespServerFact]
    public async Task SubscribeAsync_WhenSentinelFailsOverAStoppedPrimary_ResyncsAndDeliversLaterChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = await RespValkeySentinelServer.StartAsync(cancellationToken);
        var target = await RespConformance.CreateTargetAsync(
            server.Endpoint,
            RespProfiles.Valkey,
            cancellationToken
        );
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

        var beforePayload = "before"u8.ToArray();
        await notifications.PublishAsync(topic, beforePayload, null, cancellationToken);
        var beforeKey = keyspace.CreateKey(RespTestSupport.WatchedName, BeforeName);
        await records.CreateAsync(
            beforeKey,
            value,
            RecordLifetime.Persistent,
            null,
            cancellationToken
        );

        var beforeMessage = await RespTestSupport.NextAsync(messageEnumerator, cancellationToken);
        Assert.Equal(NotificationKind.Message, beforeMessage.Kind);
        var beforeReceived = beforeMessage.Payload.ToArray();
        Assert.Equal(beforePayload, beforeReceived);
        var beforeChange = await RespTestSupport.NextAsync(changeEnumerator, cancellationToken);
        Assert.Equal(RecordChangeKind.Written, beforeChange.Kind);

        await server.WaitForReplicaAsync(cancellationToken);
        await server.StopPrimaryAsync(cancellationToken);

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
    }

    #endregion

    #region ProbeAsync Tests

    [RespServerFact]
    public async Task ProbeAsync_WhenTheRegistrationNamesLocalSentinelsAndTheirService_PassesAgainstThePrimary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = await RespValkeySentinelServer.StartAsync(cancellationToken);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var provider = CreateRegisteredProvider(server.Endpoint, services);
        await using var disposable = Assert.IsAssignableFrom<IAsyncDisposable>(provider);

        var failure = await Record.ExceptionAsync(() =>
            provider.ProbeAsync(cancellationToken).AsTask()
        );

        Assert.Null(failure);
    }

    [RespServerFact]
    public async Task ProbeAsync_WhenTheRegistrationNamesASentinelWithoutItsService_ThrowsUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = await RespValkeySentinelServer.StartAsync(cancellationToken);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var provider = CreateRegisteredProvider(server.SentinelEndpoint, services);
        await using var disposable = Assert.IsAssignableFrom<IAsyncDisposable>(provider);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await provider.ProbeAsync(cancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion
}
