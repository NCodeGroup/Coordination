// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdComparesTests
{
    private static byte[] Key { get; } = "a/"u8.ToArray();

    private static byte[] RangeEnd { get; } = "a0"u8.ToArray();

    private static string Serialize(EtcdCompare compare)
    {
        var request = new EtcdTxnRequest { Compare = [compare] };

        return JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdTxnRequest);
    }

    #region Absent Tests

    [Fact]
    public void Absent_Key_ComparesTheCreationRevisionWithZero()
    {
        var compare = EtcdCompares.Absent(Key);

        var json = Serialize(compare);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"CREATE\",\"key\":\"YS8=\"}],\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region NoneIn Tests

    [Fact]
    public void NoneIn_Range_ComparesTheCreationRevisionOfEveryKeyWithZero()
    {
        var compare = EtcdCompares.NoneIn(Key, RangeEnd);

        var json = Serialize(compare);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"CREATE\",\"key\":\"YS8=\",\"range_end\":\"YTA=\"}],"
                + "\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region CreatedAt Tests

    [Fact]
    public void CreatedAt_KeyAndRevision_ComparesTheCreationRevision()
    {
        var compare = EtcdCompares.CreatedAt(Key, 7);

        var json = Serialize(compare);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"CREATE\",\"key\":\"YS8=\",\"create_revision\":\"7\"}],"
                + "\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region Present Tests

    [Fact]
    public void Present_Key_ComparesTheVersionAboveZero()
    {
        var compare = EtcdCompares.Present(Key);

        var json = Serialize(compare);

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
        var compare = EtcdCompares.Unchanged(Key, 7);

        var json = Serialize(compare);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"MOD\",\"key\":\"YS8=\",\"mod_revision\":\"7\"}],"
                + "\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region NoneCreatedSince Tests

    [Fact]
    public void NoneCreatedSince_RangeAndRevision_ComparesEveryCreationBelowTheNextRevision()
    {
        var compare = EtcdCompares.NoneCreatedSince(Key, RangeEnd, 7);

        var json = Serialize(compare);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"LESS\",\"target\":\"CREATE\",\"key\":\"YS8=\",\"range_end\":\"YTA=\","
                + "\"create_revision\":\"8\"}],\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion

    #region UnchangedSince Tests

    [Fact]
    public void UnchangedSince_RangeAndRevision_ComparesEveryKeyBelowTheNextRevision()
    {
        var compare = EtcdCompares.UnchangedSince(Key, RangeEnd, 7);

        var json = Serialize(compare);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"LESS\",\"target\":\"MOD\",\"key\":\"YS8=\",\"range_end\":\"YTA=\","
                + "\"mod_revision\":\"8\"}],\"success\":[],\"failure\":[]}",
            json
        );
    }

    #endregion
}
