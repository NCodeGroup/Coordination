// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Tests;

/// <summary>
/// Proves that an etcd member keeps every write it acknowledged across a restart, each test restarting a member of its
/// own whose data is on disk.
/// </summary>
public sealed class EtcdProviderRestartTests
{
    /// <summary>
    /// The number of records that a test writes before the restart.
    /// </summary>
    private const int Writes = 12;

    #region ReadAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task ReadAsync_AfterTheSingleMemberRestarts_FindsEveryAcknowledgedWrite(
        string release
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var image = EtcdImages.Of(release);
        await using var cluster = await EtcdCluster.StartOnDiskAsync(image, 1, cancellationToken);
        var keyspace = EtcdFaultSupport.CreateKeyspace();
        var value = "v"u8.ToArray();
        List<CoordinationKey> keys = [];
        await using (
            var provider = await EtcdFaultSupport.CreateProviderAsync(
                cluster.Endpoints,
                EtcdProfiles.SingleMember,
                EtcdSettings.DefaultRequestTimeout,
                cancellationToken
            )
        )
        {
            var records = EtcdFaultSupport.GetService<IRecordService>(provider);
            for (var index = 0; index < Writes; index++)
            {
                var key = keyspace.CreateKey("w", index);
                await records.CreateAsync(
                    key,
                    value,
                    RecordLifetime.Persistent,
                    null,
                    cancellationToken
                );
                keys.Add(key);
            }
        }

        await cluster.StopAsync(0, cancellationToken);
        await cluster.StartAgainAsync(0, cancellationToken);

        await using var restarted = await EtcdFaultSupport.CreateProviderAsync(
            cluster.Endpoints,
            EtcdProfiles.SingleMember,
            EtcdSettings.DefaultRequestTimeout,
            cancellationToken
        );
        var restartedRecords = EtcdFaultSupport.GetService<IRecordService>(restarted);
        foreach (var key in keys)
        {
            var stored = await EtcdFaultSupport.WaitUntilAnsweredAsync(
                token => restartedRecords.ReadAsync(key, null, token),
                cancellationToken
            );
            Assert.NotNull(stored);
            var actual = stored.Value.ToArray();
            Assert.Equal(value, actual);
        }
    }

    #endregion
}
