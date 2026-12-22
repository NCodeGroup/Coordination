// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulOperationsTests
{
    private const string Path = "p/k/";

    private const ulong Index = 42;

    private const ulong Flags = 7;

    private const string Session = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private static byte[] Value { get; } = [1, 2];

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

    #region CheckSession Tests

    [Fact]
    public void CheckSession_PathAndSession_ChecksTheSessionsLock()
    {
        var operation = ConsulOperations.CheckSession(Path, Session);

        Assert.Equal(ConsulTxnKv.Verbs.CheckSession, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Session, operation.Session);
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
        var operation = ConsulOperations.Set(Path, Value, Flags);

        Assert.Equal(ConsulTxnKv.Verbs.Set, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Value, operation.Value);
        Assert.Equal(Flags, operation.Flags);
    }

    #endregion

    #region Lock Tests

    [Fact]
    public void Lock_SetAndSession_LocksTheKeyWithTheSetsValueAndFlags()
    {
        var set = ConsulOperations.Set(Path, Value, Flags);

        var operation = ConsulOperations.Lock(set, Session);

        Assert.Equal(ConsulTxnKv.Verbs.Lock, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Value, operation.Value);
        Assert.Equal(Flags, operation.Flags);
        Assert.Equal(Session, operation.Session);
    }

    [Fact]
    public void Lock_NullWrite_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulOperations.Lock(null!, Session)
        );

        Assert.Equal("write", exception.ParamName);
    }

    [Fact]
    public void Lock_NullSession_Throws()
    {
        var set = ConsulOperations.Set(Path, Value, Flags);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulOperations.Lock(set, null!)
        );

        Assert.Equal("session", exception.ParamName);
    }

    #endregion

    #region Unlock Tests

    [Fact]
    public void Unlock_SetAndSession_UnlocksTheKeyWithTheSetsValueAndFlags()
    {
        var set = ConsulOperations.Set(Path, Value, Flags);

        var operation = ConsulOperations.Unlock(set, Session);

        Assert.Equal(ConsulTxnKv.Verbs.Unlock, operation.Verb);
        Assert.Equal(Path, operation.Key);
        Assert.Equal(Value, operation.Value);
        Assert.Equal(Flags, operation.Flags);
        Assert.Equal(Session, operation.Session);
    }

    [Fact]
    public void Unlock_NullWrite_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulOperations.Unlock(null!, Session)
        );

        Assert.Equal("write", exception.ParamName);
    }

    [Fact]
    public void Unlock_NullSession_Throws()
    {
        var set = ConsulOperations.Set(Path, Value, Flags);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulOperations.Unlock(set, null!)
        );

        Assert.Equal("session", exception.ParamName);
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
