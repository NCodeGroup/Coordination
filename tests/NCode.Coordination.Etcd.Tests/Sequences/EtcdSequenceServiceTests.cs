// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Tests.Servers;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTallyAnswers;

namespace NCode.Coordination.Etcd.Sequences.Tests;

public sealed class EtcdSequenceServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdSequenceService CreateService(params IEnumerable<string> answers)
    {
        var server = EtcdScriptedServers.Create(Scope, answers);
        var leases = new EtcdLeases(server, TimeProvider.System);
        var conflicts = EtcdTestScope.CreateConflicts();
        var tallies = EtcdTestScope.CreateTallies(
            server,
            leases,
            conflicts,
            EtcdSequenceService.Kind
        );

        return new EtcdSequenceService(tallies);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullTallies_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new EtcdSequenceService(null!));

        Assert.Equal("tallies", exception.ParamName);
    }

    #endregion

    #region NextAsync Tests

    [Fact]
    public async Task NextAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.NextAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task NextAsync_SequenceAtTheLargestNumber_ThrowsLimitExceeded()
    {
        var key = Keyspace.CreateKey("a");
        var stored = Stored(key, long.MaxValue, 3);
        var answer = Held(3, stored);
        var service = CreateService(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.NextAsync(key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdSequenceService.ExhaustedMessage, exception.Message);
    }

    #endregion

    #region ReserveAsync Tests

    [Fact]
    public async Task ReserveAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.ReserveAsync(null!, 1, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(CoordinationLimits.MaxSequenceBlock)]
    public async Task ReserveAsync_CountAtABound_ReservesTheBlock(int count)
    {
        var read = Held(3, Empty);
        var written = Held(4, Done);
        var service = CreateService(read, written);
        var key = Keyspace.CreateKey("a");

        var block = await service.ReserveAsync(
            key,
            count,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(1, block.First);
        Assert.Equal(count, block.Count);
    }

    #endregion
}
