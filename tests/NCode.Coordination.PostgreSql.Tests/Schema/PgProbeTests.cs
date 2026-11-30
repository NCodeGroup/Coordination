// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.PostgreSql.Server;
using Npgsql;

namespace NCode.Coordination.PostgreSql.Schema.Tests;

public sealed class PgProbeTests
{
    // The broadcast address isn't local, so the TLS rule refuses it, and a connection to it fails on this machine.
    private const string UnencryptedRemoteConnectionString =
        "Host=255.255.255.255;Port=1;Timeout=1";

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_MultiplexingDataSource_ThrowsUnsupportedBeforeConnecting()
    {
        await using var source = PgSource.FromConnectionString(
            "Host=127.0.0.1;Port=1;Multiplexing=true"
        );
        var server = new PgServer(source, PgSettings.Default);
        var probe = new PgProbe(server, source, PostgreSqlProfiles.Standalone, PgSettings.Default);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await probe.RunAsync(CancellationToken.None)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(PgProbe.MultiplexingMessage, exception.Message);
    }

    [Fact]
    public async Task RunAsync_DataSourceWithoutKeepAlive_ThrowsUnsupportedBeforeConnecting()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1");
        await using var source = PgSource.FromDataSource(dataSource);
        var server = new PgServer(source, PgSettings.Default);
        var probe = new PgProbe(server, source, PostgreSqlProfiles.Standalone, PgSettings.Default);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await probe.RunAsync(CancellationToken.None)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(PgProbe.NoKeepAliveMessage, exception.Message);
    }

    [Fact]
    public async Task RunAsync_UnencryptedRemoteHost_ThrowsUnsupportedBeforeConnecting()
    {
        await using var source = PgSource.FromConnectionString(UnencryptedRemoteConnectionString);
        var server = new PgServer(source, PgSettings.Default);
        var probe = new PgProbe(server, source, PostgreSqlProfiles.Standalone, PgSettings.Default);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await probe.RunAsync(CancellationToken.None)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(PgProbe.UnencryptedMessage, exception.Message);
    }

    [Fact]
    public async Task RunAsync_UnencryptedRemoteHostAllowed_TriesToConnect()
    {
        var settings = PgSettings.Default with { AllowUnencryptedConnections = true };
        await using var source = PgSource.FromConnectionString(UnencryptedRemoteConnectionString);
        var server = new PgServer(source, settings);
        var probe = new PgProbe(server, source, PostgreSqlProfiles.Standalone, settings);

        var exception = await Assert.ThrowsAsync<CoordinationException>(async () =>
            await probe.RunAsync(CancellationToken.None)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion

    #region CheckVersionAndRole Tests

    [Fact]
    public void CheckVersionAndRole_Version14_ThrowsUnsupported()
    {
        var expected = PgProbe.TooOldMessage(140000);
        var exception = Assert.Throws<CoordinationException>(() =>
            PgProbe.CheckVersionAndRole(140000, inRecovery: false)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public void CheckVersionAndRole_Version15_Passes()
    {
        PgProbe.CheckVersionAndRole(150000, inRecovery: false);
    }

    #endregion

    #region CheckSynchronousStandby Tests

    [Theory]
    [InlineData("on")]
    [InlineData("remote_apply")]
    public void CheckSynchronousStandby_StandbyNamedAndCommitWaitsForIt_Passes(string commit)
    {
        PgProbe.CheckSynchronousStandby(PostgreSqlProfiles.Synchronous, commit, "standby1");
    }

    [Theory]
    [InlineData("remote_write", "standby1")]
    [InlineData("local", "standby1")]
    [InlineData("on", "")]
    public void CheckSynchronousStandby_CommitOrStandbyMissing_ThrowsUnsupported(
        string commit,
        string names
    )
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            PgProbe.CheckSynchronousStandby(PostgreSqlProfiles.Synchronous, commit, names)
        );

        var expected = PgProbe.NoSynchronousStandbyMessage(
            PostgreSqlProfiles.Synchronous.Name,
            names,
            commit
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.Equal(expected, exception.Message);
    }

    #endregion
}
