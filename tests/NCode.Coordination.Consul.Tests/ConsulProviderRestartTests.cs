// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// Proves that a Consul server keeps every write it acknowledged across a restart, each test restarting a server of its
/// own whose data is on disk.
/// </summary>
public sealed class ConsulProviderRestartTests
{
    /// <summary>
    /// The number of records that a test writes before the restart.
    /// </summary>
    private const int Writes = 12;

    /// <summary>
    /// The number of servers of each test's cluster.
    /// </summary>
    private const int ServerCount = 1;

    /// <summary>
    /// The index of the one server of each test's cluster.
    /// </summary>
    private const int OnlyServer = 0;

    /// <summary>
    /// Gets the value of each record that a test writes.
    /// </summary>
    private static ReadOnlyMemory<byte> Value { get; } = "v"u8.ToArray();

    #region ReadAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task ReadAsync_AfterTheSingleServerRestarts_FindsEveryAcknowledgedWrite(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = ConsulImages.Of(release);
        await using var cluster = await ConsulCluster.StartOnDiskAsync(
            image,
            ServerCount,
            cancellationToken
        );
        var keyspace = ConsulFaultSupport.CreateKeyspace();
        var expected = Value.ToArray();
        List<CoordinationKey> keys = [];
        await using (
            var provider = await ConsulFaultSupport.CreateProviderAsync(
                cluster.Address,
                ConsulProfiles.SingleServer,
                cancellationToken
            )
        )
        {
            var records = ConsulFaultSupport.GetService<IRecordService>(provider);
            for (var index = 0; index < Writes; index++)
            {
                var key = keyspace.CreateKey("w", index);
                await records.CreateAsync(
                    key,
                    Value,
                    RecordLifetime.Persistent,
                    null,
                    cancellationToken
                );
                keys.Add(key);
            }
        }

        await cluster.StopAsync(OnlyServer, cancellationToken);
        await cluster.StartAgainAsync(OnlyServer, cancellationToken);

        await using var restarted = await ConsulFaultSupport.CreateProviderAsync(
            cluster.Address,
            ConsulProfiles.SingleServer,
            cancellationToken
        );
        var restartedRecords = ConsulFaultSupport.GetService<IRecordService>(restarted);
        foreach (var key in keys)
        {
            var stored = await ConsulFaultSupport.WaitUntilAnsweredAsync(
                token => restartedRecords.ReadAsync(key, null, token),
                cancellationToken
            );
            Assert.NotNull(stored);
            var actual = stored.Value.ToArray();
            Assert.Equal(expected, actual);
        }
    }

    #endregion
}
