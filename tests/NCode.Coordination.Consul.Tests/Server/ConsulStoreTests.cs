// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulStoreTests : IDisposable
{
    private const string CheckedPath = "ncode-coordination/checked/";

    private const string WrittenPath = "ncode-coordination/written/";

    private const string KeyspacePath = "ncode-coordination/prod/";

    private const string WrittenRoute = "/v1/kv/ncode-coordination/written/";

    private const string StoredBody =
        """[{"Key":"ncode-coordination/written/","Value":"AQ==","ModifyIndex":5}]""";

    private const ulong CheckedIndex = 5;

    private const ulong WrittenIndex = 9;

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulTxnKv[] CheckThenWrite()
    {
        var check = ConsulOperations.CheckNotExists(CheckedPath);
        byte[] value = [1];
        var write = ConsulOperations.Set(WrittenPath, value, 0);

        return [check, write];
    }

    private static ConsulScriptedAnswer AppliedAtTwoIndexes()
    {
        var checkedEntry = new ConsulKvEntry { Key = CheckedPath, ModifyIndex = CheckedIndex };
        var writtenEntry = new ConsulKvEntry { Key = WrittenPath, ModifyIndex = WrittenIndex };

        return ConsulScriptedAnswer.AppliedWith(checkedEntry, writtenEntry);
    }

    private ConsulStore CreateStore(ConsulScriptedHandler handler) =>
        ConsulScriptedServers.CreateStore(Scope, handler, TimeProvider.System);

    #region TransactAsync Tests

    [Fact]
    public async Task TransactAsync_Applied_ReturnsApplied()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var failed = await store.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.Equal(ConsulStore.Applied, failed);
    }

    [Fact]
    public async Task TransactAsync_CheckFailed_ReturnsItsPosition()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var failed = await store.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.Equal(0, failed);
    }

    [Fact]
    public async Task TransactAsync_WriteRefusedWhileItsKeyIsReadable_ThrowsUnavailableNotAppliedWithTheRefusedMessage()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(1);
        var stored = ConsulScriptedAnswer.Ok(StoredBody);
        var handler = new ConsulScriptedHandler(rolledBack, stored);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();
        const string expected =
            "Consul refused a write of the transaction after each of its checks passed, so the transaction wrote nothing.";

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            store.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public async Task TransactAsync_WriteRefused_ReadsTheKeyOfTheWrite()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(1);
        var stored = ConsulScriptedAnswer.Ok(StoredBody);
        var handler = new ConsulScriptedHandler(rolledBack, stored);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var exception = await Record.ExceptionAsync(() =>
            store.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.IsType<CoordinationException>(exception);
        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(HttpMethod.Get, requests[1].Method);
        Assert.Equal(WrittenRoute, requests[1].Target);
    }

    [Fact]
    public async Task TransactAsync_WriteRefusedWhileItsKeyIsForbidden_ThrowsAccessDenied()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(1);
        var handler = new ConsulScriptedHandler(rolledBack, ConsulScriptedAnswer.Forbidden);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            store.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
    }

    [Fact]
    public async Task TransactAsync_FailureOfNoOperationItSent_ThrowsUnavailableWithoutReadingAKey()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(9);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            store.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TransactAsync_NullOperations_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.TransactAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public async Task TransactAsync_DeleteCasAmongTheChecksFailed_ReturnsItsPosition()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(1);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var check = ConsulOperations.CheckNotExists(CheckedPath);
        var expired = ConsulOperations.DeleteCas(WrittenPath, 5);
        byte[] value = [1];
        var write = ConsulOperations.Set(WrittenPath, value, 0);
        ConsulTxnKv[] operations = [check, expired, write];

        var failed = await store.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.Equal(1, failed);
    }

    [Fact]
    public async Task TransactAsync_TransactionWithoutChecksRolledBack_ThrowsUnavailable()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var stored = ConsulScriptedAnswer.Ok(StoredBody);
        var handler = new ConsulScriptedHandler(rolledBack, stored);
        var store = CreateStore(handler);
        var delete = ConsulOperations.Delete(WrittenPath);
        ConsulTxnKv[] operations = [delete];

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            store.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
    }

    #endregion

    #region TransactExpiringAsync Tests

    [Fact]
    public async Task TransactExpiringAsync_NullOperations_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store
                .TransactExpiringAsync(null!, KeyspacePath, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public async Task TransactExpiringAsync_NullKeyspacePath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        List<ConsulTxnKv> operations = [.. CheckThenWrite()];

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store
                .TransactExpiringAsync(operations, null!, TestContext.Current.CancellationToken)
                .AsTask()
        );

        Assert.Equal("keyspacePath", exception.ParamName);
    }

    [Fact]
    public async Task TransactExpiringAsync_Applied_ReturnsApplied()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        List<ConsulTxnKv> operations = [.. CheckThenWrite()];

        var failed = await store.TransactExpiringAsync(
            operations,
            KeyspacePath,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ConsulStore.Applied, failed);
    }

    [Fact]
    public async Task TransactExpiringAsync_Applied_MarksTheKeyspaceRegistered()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        List<ConsulTxnKv> operations = [.. CheckThenWrite()];
        List<ConsulTxnKv> later = [];

        await store.TransactExpiringAsync(
            operations,
            KeyspacePath,
            TestContext.Current.CancellationToken
        );

        store.Expiry.AddRegistration(later, KeyspacePath);
        Assert.Empty(later);
    }

    [Fact]
    public async Task TransactExpiringAsync_CheckFailed_LeavesTheKeyspaceUnregistered()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        List<ConsulTxnKv> operations = [.. CheckThenWrite()];
        List<ConsulTxnKv> later = [];

        await store.TransactExpiringAsync(
            operations,
            KeyspacePath,
            TestContext.Current.CancellationToken
        );

        store.Expiry.AddRegistration(later, KeyspacePath);
        Assert.Single(later);
    }

    #endregion

    #region TransactWritingAsync Tests

    [Fact]
    public async Task TransactWritingAsync_NullOperations_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.TransactWritingAsync(null!, null, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public async Task TransactWritingAsync_Applied_ReturnsApplied()
    {
        var applied = AppliedAtTwoIndexes();
        var handler = new ConsulScriptedHandler(applied);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var (failed, _) = await store.TransactWritingAsync(
            operations,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ConsulStore.Applied, failed);
    }

    [Fact]
    public async Task TransactWritingAsync_Applied_ReturnsTheHighestModifyIndexOfItsResults()
    {
        var applied = AppliedAtTwoIndexes();
        var handler = new ConsulScriptedHandler(applied);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var (_, index) = await store.TransactWritingAsync(
            operations,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(WrittenIndex, index);
    }

    [Fact]
    public async Task TransactWritingAsync_AppliedWithoutResults_ReturnsNoIndex()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var (_, index) = await store.TransactWritingAsync(
            operations,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0UL, index);
    }

    [Fact]
    public async Task TransactWritingAsync_CheckFailed_ReturnsItsPosition()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var (failed, _) = await store.TransactWritingAsync(
            operations,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, failed);
    }

    [Fact]
    public async Task TransactWritingAsync_CheckFailed_ReturnsNoIndex()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();

        var (_, index) = await store.TransactWritingAsync(
            operations,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0UL, index);
    }

    [Fact]
    public async Task TransactWritingAsync_AppliedWithAKeyspacePath_MarksTheKeyspaceRegistered()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();
        List<ConsulTxnKv> later = [];

        await store.TransactWritingAsync(
            operations,
            KeyspacePath,
            TestContext.Current.CancellationToken
        );

        store.Expiry.AddRegistration(later, KeyspacePath);
        Assert.Empty(later);
    }

    [Fact]
    public async Task TransactWritingAsync_AppliedWithoutAKeyspacePath_LeavesTheKeyspaceUnregistered()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();
        List<ConsulTxnKv> later = [];

        await store.TransactWritingAsync(operations, null, TestContext.Current.CancellationToken);

        store.Expiry.AddRegistration(later, KeyspacePath);
        Assert.Single(later);
    }

    [Fact]
    public async Task TransactWritingAsync_CheckFailedWithAKeyspacePath_LeavesTheKeyspaceUnregistered()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckThenWrite();
        List<ConsulTxnKv> later = [];

        await store.TransactWritingAsync(
            operations,
            KeyspacePath,
            TestContext.Current.CancellationToken
        );

        store.Expiry.AddRegistration(later, KeyspacePath);
        Assert.Single(later);
    }

    #endregion
}
