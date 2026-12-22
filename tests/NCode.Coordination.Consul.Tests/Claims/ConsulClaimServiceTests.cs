// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Claims.Tests;

public sealed class ConsulClaimServiceTests : IDisposable
{
    private const string ClaimPath = "ncode-coordination/prod/ttcell/_k/tjob/_3600000/";

    private const ulong LiveDeadline = 1_767_229_200_000;

    private const ulong WrittenDeadline = 1_767_225_660_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Name { get; } = Keyspace.CreateKey("job");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset WindowStart { get; } = DateTimeOffset.UnixEpoch.AddHours(1);

    private static TimeSpan Hour { get; } = TimeSpan.FromHours(1);

    private static TimeWindow Window { get; } = new(WindowStart, Hour);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static OperationOptions WithExtension { get; } =
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("consul.unknown", "on"),
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private ConsulClaimService CreateService(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        return new ConsulClaimService(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulClaimService(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region TryClaimAsync Tests

    [Fact]
    public async Task TryClaimAsync_NullName_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryClaimAsync(
                    null!,
                    Window,
                    TimeToLive,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public async Task TryClaimAsync_NullWindow_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryClaimAsync(Name, null!, TimeToLive, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("window", exception.ParamName);
    }

    [Fact]
    public async Task TryClaimAsync_NullTimeToLive_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service
                .TryClaimAsync(Name, Window, null!, null, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task TryClaimAsync_OptionsWithAnExtension_ThrowsUnsupportedWithoutARequest()
    {
        var handler = new ConsulScriptedHandler();
        var service = CreateService(handler);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service
                .TryClaimAsync(
                    Name,
                    Window,
                    TimeToLive,
                    WithExtension,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task TryClaimAsync_UnclaimedWindow_ReturnsClaimed()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        var status = await service.TryClaimAsync(
            Name,
            Window,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ClaimStatus.Claimed, status);
    }

    [Fact]
    public async Task TryClaimAsync_Window_ChecksThatTheKeyOfTheWindowsStartIsAbsent()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.TryClaimAsync(
            Name,
            Window,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(ClaimPath, operations[0].Key);
    }

    [Fact]
    public async Task TryClaimAsync_Window_WritesTheDeadlineOfTheTimeToLive()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var service = CreateService(handler);

        await service.TryClaimAsync(
            Name,
            Window,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(WrittenDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task TryClaimAsync_ClaimedWindow_ReturnsTaken()
    {
        var existed = ConsulScriptedAnswer.RolledBack(0);
        var entry = new ConsulKvEntry { Key = ClaimPath, Flags = LiveDeadline };
        var live = ConsulScriptedAnswer.Stored(entry);
        var handler = new ConsulScriptedHandler(existed, live);
        var service = CreateService(handler);

        var status = await service.TryClaimAsync(
            Name,
            Window,
            TimeToLive,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ClaimStatus.Taken, status);
    }

    #endregion
}
