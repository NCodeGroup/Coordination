// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulOperationsTests
{
    private const string Path = "p/k/";

    private const ulong Index = 42;

    #region CheckNotExists Tests

    [Fact]
    public void CheckNotExists_Path_ChecksThatTheKeyIsAbsent()
    {
        var operation = ConsulOperations.CheckNotExists(Path);

        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operation.Verb);
        Assert.Equal(Path, operation.Key);
    }

    #endregion

    #region CheckIndex Tests

    [Fact]
    public void CheckIndex_PathAndIndex_ChecksTheModifyIndex()
    {
        var operation = ConsulOperations.CheckIndex(Path, Index);

        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Index, operation.Index);
    }

    #endregion

    #region Unchanged Tests

    [Fact]
    public void Unchanged_AbsentKey_ChecksThatTheKeyIsAbsent()
    {
        var operation = ConsulOperations.Unchanged(Path, null);

        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operation.Verb);
        Assert.Equal(Path, operation.Key);
    }

    [Fact]
    public void Unchanged_StoredKey_ChecksItsModifyIndex()
    {
        var stored = new ConsulKvEntry { Key = Path, ModifyIndex = Index };

        var operation = ConsulOperations.Unchanged(Path, stored);

        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operation.Verb);
        Assert.Equal(Index, operation.Index);
    }

    #endregion

    #region DeleteCas Tests

    [Fact]
    public void DeleteCas_PathAndIndex_DeletesAtTheModifyIndex()
    {
        var operation = ConsulOperations.DeleteCas(Path, Index);

        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Index, operation.Index);
    }

    #endregion

    #region Guard Tests

    [Fact]
    public void Guard_LiveKey_ChecksItsModifyIndex()
    {
        var stored = new ConsulKvEntry { Key = Path, ModifyIndex = Index };

        var operation = ConsulOperations.Guard(Path, stored, live: true);

        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Index, operation.Index);
    }

    [Fact]
    public void Guard_KeyPastItsDeadline_DeletesItAtItsModifyIndex()
    {
        var stored = new ConsulKvEntry { Key = Path, ModifyIndex = Index };

        var operation = ConsulOperations.Guard(Path, stored, live: false);

        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Index, operation.Index);
    }

    #endregion

    #region Set Tests

    [Fact]
    public void Set_PathValueAndFlags_WritesThem()
    {
        const ulong flags = 7;
        byte[] value = [1, 2];

        var operation = ConsulOperations.Set(Path, value, flags);

        Assert.Equal(ConsulTxnKv.Verbs.Set, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(value, operation.Value);
        Assert.Equal(flags, operation.Flags);
    }

    #endregion

    #region Delete Tests

    [Fact]
    public void Delete_Path_DeletesTheKey()
    {
        var operation = ConsulOperations.Delete(Path);

        Assert.Equal(ConsulTxnKv.Verbs.Delete, operation.Verb);
        Assert.Equal(Path, operation.Key);
    }

    #endregion

    #region DeleteTree Tests

    [Fact]
    public void DeleteTree_Prefix_DeletesEveryKeyUnderIt()
    {
        var operation = ConsulOperations.DeleteTree(Path);

        Assert.Equal(ConsulTxnKv.Verbs.DeleteTree, operation.Verb);
        Assert.Equal(Path, operation.Key);
    }

    #endregion
}
