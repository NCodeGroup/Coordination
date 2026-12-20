// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;

namespace NCode.Coordination.Etcd.Sequences.Tests;

public sealed class EtcdSequenceServiceTests : IDisposable
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static EtcdKeys CreateKeys() => new(EtcdTestScope.KeyPrefix);

    private static EtcdConflicts CreateConflicts()
    {
        var jitter = new EtcdRandomJitter();

        return new EtcdConflicts(1, TimeProvider.System, jitter);
    }

    private EtcdSequenceService CreateService(params IEnumerable<string> answers)
    {
        var server = EtcdScriptedServers.Create(Scope, answers);
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        return new EtcdSequenceService(server, keys, conflicts);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var keys = CreateKeys();
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSequenceService(null!, keys, conflicts)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var conflicts = CreateConflicts();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSequenceService(server, null!, conflicts)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullConflicts_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdSequenceService(server, keys, null!)
        );

        Assert.Equal("conflicts", exception.ParamName);
    }

    #endregion

    #region NextAsync Tests

    [Fact]
    public async Task NextAsync_SequenceAtTheLargestNumber_ThrowsLimitExceeded()
    {
        var key = Keyspace.CreateKey("a");
        var value = EtcdStates.Write(key, long.MaxValue);
        var stored = Convert.ToBase64String(value);
        var answer = $$"""{"kvs":[{"value":"{{stored}}","mod_revision":"3"}]}""";
        var service = CreateService(answer);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            service.NextAsync(key, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(EtcdSequenceService.ExhaustedMessage, exception.Message);
    }

    #endregion
}
