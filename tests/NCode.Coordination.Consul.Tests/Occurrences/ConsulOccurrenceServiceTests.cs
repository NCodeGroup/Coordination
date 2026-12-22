// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Occurrences.Tests;

public sealed class ConsulOccurrenceServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private ConsulOccurrenceService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        return new ConsulOccurrenceService(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulOccurrenceService(null!)
        );

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region TryRecordAsync Tests

    [Fact]
    public async Task TryRecordAsync_NullKey_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryRecordAsync(null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task TryRecordAsync_NullTimeToLive_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);
        var key = Keyspace.CreateKey("o");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.TryRecordAsync(key, null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task TryRecordAsync_KeyDeletedBetweenTheCheckAndTheRead_RecordsItOnTheNextAttempt()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            existed,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var service = CreateService(handler);
        var key = Keyspace.CreateKey("o");

        var status = await service.TryRecordAsync(
            key,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(OccurrenceStatus.Recorded, status);
        Assert.Equal(3, handler.Requests.Count);
    }

    #endregion
}
