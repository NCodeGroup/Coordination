// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdComparesTests
{
    private static readonly byte[] Key = "a/"u8.ToArray();
    private static readonly byte[] RangeEnd = "a0"u8.ToArray();

    private static string Serialize(EtcdCompare compare)
    {
        return JsonSerializer.Serialize(
            new EtcdTxnRequest { Compare = [compare] },
            EtcdJsonContext.Default.EtcdTxnRequest
        );
    }

    #region Absent Tests

    [Fact]
    public void Absent_Key_ComparesTheCreationRevisionWithZero()
    {
        var json = Serialize(EtcdCompares.Absent(Key));

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"CREATE\",\"key\":\"YS8=\"}],\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region Present Tests

    [Fact]
    public void Present_Key_ComparesTheVersionAboveZero()
    {
        var json = Serialize(EtcdCompares.Present(Key));

        Assert.Equal(
            "{\"compare\":[{\"result\":\"GREATER\",\"target\":\"VERSION\",\"key\":\"YS8=\"}],\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region Unchanged Tests

    [Fact]
    public void Unchanged_KeyAndRevision_ComparesTheModificationRevision()
    {
        var json = Serialize(EtcdCompares.Unchanged(Key, 7));

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"MOD\",\"key\":\"YS8=\",\"mod_revision\":\"7\"}],"
                + "\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region UnchangedSince Tests

    [Fact]
    public void UnchangedSince_RangeAndRevision_ComparesEveryKeyBelowTheNextRevision()
    {
        var json = Serialize(EtcdCompares.UnchangedSince(Key, RangeEnd, 7));

        Assert.Equal(
            "{\"compare\":[{\"result\":\"LESS\",\"target\":\"MOD\",\"key\":\"YS8=\",\"range_end\":\"YTA=\","
                + "\"mod_revision\":\"8\"}],\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion
}
