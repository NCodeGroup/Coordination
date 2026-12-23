// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulStoreTests : IDisposable
{
    private const string CheckedPath = "ncode-coordination/checked/";

    private const string WrittenPath = "ncode-coordination/written/";

    private const string KeyspacePath = "ncode-coordination/prod/";

    private const string ExpiringPath = "ncode-coordination/prod/_o/tocc/";

    private const string ExpiringRoute = "/v1/kv/ncode-coordination/prod/_o/tocc/?consistent";

    private const string WrittenRoute = "/v1/kv/ncode-coordination/written/";

    private const string ConsistentRoute = "/v1/kv/ncode-coordination/written/?consistent";

    private const string StoredBody =
        """[{"Key":"ncode-coordination/written/","Value":"AQ==","ModifyIndex":5}]""";

    private const ulong CheckedIndex = 5;

    private const ulong WrittenIndex = 9;

    private const string Session = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const long Now = 1_767_225_600_000;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong LiveDeadline = 1_767_225_601_000;

    private const ulong WrittenDeadline = 1_767_225_660_000;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static ConsulExpiringWrite ExpiringWrite { get; } =
        new()
        {
            KeyspacePath = KeyspacePath,
            Path = ExpiringPath,
            Value = [1],
            TimeToLive = TimeToLive,
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulTxnKv[] CheckThenWrite()
    {
        var check = ConsulOperations.CheckNotExists(CheckedPath);
        byte[] value = [1];
        var write = ConsulOperations.Set(WrittenPath, value, 0);

        return [check, write];
    }

    private static ConsulTxnKv[] CheckSessionThenLock()
    {
        var session = ConsulOperations.CheckSession(CheckedPath, Session);
        var absent = ConsulOperations.CheckNotExists(WrittenPath);
        byte[] value = [1];
        var set = ConsulOperations.Set(WrittenPath, value, 0);
        var locked = ConsulOperations.Lock(set, Session);

        return [session, absent, locked];
    }

    private static ConsulScriptedAnswer CreatedAtTwoIndexes()
    {
        var checkedEntry = new ConsulKvEntry { Key = CheckedPath, CreateIndex = CheckedIndex };
        var writtenEntry = new ConsulKvEntry { Key = WrittenPath, CreateIndex = WrittenIndex };

        return ConsulScriptedAnswer.AppliedWith(writtenEntry, checkedEntry);
    }

    private static ConsulScriptedAnswer AppliedAtTwoIndexes()
    {
        var checkedEntry = new ConsulKvEntry { Key = CheckedPath, ModifyIndex = CheckedIndex };
        var writtenEntry = new ConsulKvEntry { Key = WrittenPath, ModifyIndex = WrittenIndex };

        return ConsulScriptedAnswer.AppliedWith(checkedEntry, writtenEntry);
    }

    private static ConsulScriptedAnswer StoredWith(ulong deadline)
    {
        byte[] value = [1];
        var entry = new ConsulKvEntry
        {
            Key = WrittenPath,
            Value = value,
            Flags = deadline,
            ModifyIndex = WrittenIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private ConsulStore CreateStoreAtStart(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);

        return ConsulScriptedServers.CreateStore(Scope, handler, time);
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

    [Fact]
    public async Task TransactAsync_CheckSessionFailed_ReturnsItsPosition()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var failed = await store.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.Equal(0, failed);
    }

    [Fact]
    public async Task TransactAsync_LockRefusedWhileItsKeyIsReadable_ReturnsLockRefused()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(2);
        var stored = ConsulScriptedAnswer.Ok(StoredBody);
        var handler = new ConsulScriptedHandler(rolledBack, stored);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var failed = await store.TransactAsync(operations, TestContext.Current.CancellationToken);

        Assert.Equal(ConsulStore.LockRefused, failed);
    }

    [Fact]
    public async Task TransactAsync_LockRefused_ReadsTheKeyOfTheLock()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(2);
        var stored = ConsulScriptedAnswer.Ok(StoredBody);
        var handler = new ConsulScriptedHandler(rolledBack, stored);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        await store.TransactAsync(operations, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(HttpMethod.Get, requests[1].Method);
        Assert.Equal(WrittenRoute, requests[1].Target);
    }

    [Fact]
    public async Task TransactAsync_LockRefusedWhileItsKeyIsForbidden_ThrowsAccessDenied()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(rolledBack, ConsulScriptedAnswer.Forbidden);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            store.TransactAsync(operations, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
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

    #region TransactCreatingAsync Tests

    [Fact]
    public async Task TransactCreatingAsync_NullOperations_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store
                .TransactCreatingAsync(
                    null!,
                    WrittenPath,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public async Task TransactCreatingAsync_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store
                .TransactCreatingAsync(
                    operations,
                    null!,
                    null,
                    TestContext.Current.CancellationToken
                )
                .AsTask()
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public async Task TransactCreatingAsync_Applied_ReturnsApplied()
    {
        var created = CreatedAtTwoIndexes();
        var handler = new ConsulScriptedHandler(created);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var (failed, _) = await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ConsulStore.Applied, failed);
    }

    [Fact]
    public async Task TransactCreatingAsync_Applied_ReturnsTheCreateIndexOfThePath()
    {
        var created = CreatedAtTwoIndexes();
        var handler = new ConsulScriptedHandler(created);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var (_, index) = await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(WrittenIndex, index);
    }

    [Fact]
    public async Task TransactCreatingAsync_TwoResultsForThePath_ReturnsTheCreateIndexOfTheLast()
    {
        var first = new ConsulKvEntry { Key = WrittenPath, CreateIndex = CheckedIndex };
        var last = new ConsulKvEntry { Key = WrittenPath, CreateIndex = WrittenIndex };
        var created = ConsulScriptedAnswer.AppliedWith(first, last);
        var handler = new ConsulScriptedHandler(created);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var (_, index) = await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(WrittenIndex, index);
    }

    [Fact]
    public async Task TransactCreatingAsync_AppliedWithoutAResultForThePath_ReturnsNoIndex()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var (_, index) = await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0UL, index);
    }

    [Fact]
    public async Task TransactCreatingAsync_CheckFailed_ReturnsItsPosition()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(1);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var (failed, _) = await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(1, failed);
    }

    [Fact]
    public async Task TransactCreatingAsync_CheckFailed_ReturnsNoIndex()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(1);
        var handler = new ConsulScriptedHandler(rolledBack);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();

        var (_, index) = await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0UL, index);
    }

    [Fact]
    public async Task TransactCreatingAsync_AppliedWithAKeyspacePath_MarksTheKeyspaceRegistered()
    {
        var created = CreatedAtTwoIndexes();
        var handler = new ConsulScriptedHandler(created);
        var store = CreateStore(handler);
        var operations = CheckSessionThenLock();
        List<ConsulTxnKv> later = [];

        await store.TransactCreatingAsync(
            operations,
            WrittenPath,
            KeyspacePath,
            TestContext.Current.CancellationToken
        );

        store.Expiry.AddRegistration(later, KeyspacePath);
        Assert.Empty(later);
    }

    #endregion

    #region ReadKeyAsync Tests

    [Fact]
    public async Task ReadKeyAsync_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStore(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.ReadKeyAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public async Task ReadKeyAsync_AbsentKey_ReturnsNull()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var store = CreateStore(handler);

        var stored = await store.ReadKeyAsync(WrittenPath, TestContext.Current.CancellationToken);

        Assert.Null(stored);
    }

    [Fact]
    public async Task ReadKeyAsync_StoredKey_ReturnsIt()
    {
        var answer = StoredWith(PastDeadline);
        var handler = new ConsulScriptedHandler(answer);
        var store = CreateStore(handler);

        var stored = await store.ReadKeyAsync(WrittenPath, TestContext.Current.CancellationToken);

        Assert.NotNull(stored);
        Assert.Equal(WrittenIndex, stored.ModifyIndex);
    }

    [Fact]
    public async Task ReadKeyAsync_Key_ReadsItConsistently()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var store = CreateStore(handler);

        await store.ReadKeyAsync(WrittenPath, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(ConsistentRoute, request.Target);
    }

    #endregion

    #region ReadLiveAsync Tests

    [Fact]
    public async Task ReadLiveAsync_AbsentKey_ReturnsNull()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var store = CreateStore(handler);

        var stored = await store.ReadLiveAsync(
            WrittenPath,
            Now,
            TestContext.Current.CancellationToken
        );

        Assert.Null(stored);
    }

    [Fact]
    public async Task ReadLiveAsync_KeyPastItsDeadline_ReturnsNull()
    {
        var answer = StoredWith(PastDeadline);
        var handler = new ConsulScriptedHandler(answer);
        var store = CreateStore(handler);

        var stored = await store.ReadLiveAsync(
            WrittenPath,
            Now,
            TestContext.Current.CancellationToken
        );

        Assert.Null(stored);
    }

    [Fact]
    public async Task ReadLiveAsync_KeyBeforeItsDeadline_ReturnsIt()
    {
        var answer = StoredWith(LiveDeadline);
        var handler = new ConsulScriptedHandler(answer);
        var store = CreateStore(handler);

        var stored = await store.ReadLiveAsync(
            WrittenPath,
            Now,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(stored);
        Assert.Equal(LiveDeadline, stored.Flags);
    }

    [Fact]
    public async Task ReadLiveAsync_KeyWithoutADeadline_ReturnsIt()
    {
        var answer = StoredWith(0);
        var handler = new ConsulScriptedHandler(answer);
        var store = CreateStore(handler);

        var stored = await store.ReadLiveAsync(
            WrittenPath,
            Now,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(stored);
        Assert.Equal(WrittenIndex, stored.ModifyIndex);
    }

    #endregion

    #region LiveOf Tests

    [Fact]
    public void LiveOf_AbsentKey_ReturnsNull()
    {
        var live = ConsulStore.LiveOf(null, Now);

        Assert.Null(live);
    }

    [Fact]
    public void LiveOf_KeyPastItsDeadline_ReturnsNull()
    {
        var entry = new ConsulKvEntry { Key = WrittenPath, Flags = PastDeadline };

        var live = ConsulStore.LiveOf(entry, Now);

        Assert.Null(live);
    }

    [Fact]
    public void LiveOf_KeyBeforeItsDeadline_ReturnsIt()
    {
        var entry = new ConsulKvEntry { Key = WrittenPath, Flags = LiveDeadline };

        var live = ConsulStore.LiveOf(entry, Now);

        Assert.Same(entry, live);
    }

    [Fact]
    public void LiveOf_KeyWithoutADeadline_ReturnsIt()
    {
        var entry = new ConsulKvEntry { Key = WrittenPath, Flags = 0 };

        var live = ConsulStore.LiveOf(entry, Now);

        Assert.Same(entry, live);
    }

    #endregion

    #region CreateExpiringAsync Tests

    [Fact]
    public async Task CreateExpiringAsync_NullWrite_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var store = CreateStoreAtStart(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            store.CreateExpiringAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("write", exception.ParamName);
    }

    [Fact]
    public async Task CreateExpiringAsync_AbsentKey_ReturnsTrue()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStoreAtStart(handler);

        var created = await store.CreateExpiringAsync(
            ExpiringWrite,
            TestContext.Current.CancellationToken
        );

        Assert.True(created);
    }

    [Fact]
    public async Task CreateExpiringAsync_AbsentKey_ChecksThatTheKeyIsAbsentFirst()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStoreAtStart(handler);

        await store.CreateExpiringAsync(ExpiringWrite, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        var operations = request.KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(ExpiringPath, operations[0].Key);
    }

    [Fact]
    public async Task CreateExpiringAsync_AbsentKey_WritesTheDeadlineInTheFlags()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStoreAtStart(handler);

        await store.CreateExpiringAsync(ExpiringWrite, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        var operations = request.KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[1].Verb);
        Assert.Equal(WrittenDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task CreateExpiringAsync_AbsentKey_WritesTheExpiryEntryAndTheKeyspacesRegistration()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var store = CreateStoreAtStart(handler);

        await store.CreateExpiringAsync(ExpiringWrite, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        var operations = request.KvOperations();
        Assert.Equal(4, operations.Length);
    }

    [Fact]
    public async Task CreateExpiringAsync_LiveKeyPresent_ReturnsFalse()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var live = StoredWith(WrittenDeadline);
        var handler = new ConsulScriptedHandler(rolledBack, live);
        var store = CreateStoreAtStart(handler);

        var created = await store.CreateExpiringAsync(
            ExpiringWrite,
            TestContext.Current.CancellationToken
        );

        Assert.False(created);
    }

    [Fact]
    public async Task CreateExpiringAsync_LiveKeyPresent_ReadsItConsistently()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var live = StoredWith(WrittenDeadline);
        var handler = new ConsulScriptedHandler(rolledBack, live);
        var store = CreateStoreAtStart(handler);

        await store.CreateExpiringAsync(ExpiringWrite, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(ExpiringRoute, requests[1].Target);
    }

    [Fact]
    public async Task CreateExpiringAsync_KeyPastItsDeadline_ReturnsTrue()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var past = StoredWith(PastDeadline);
        var handler = new ConsulScriptedHandler(rolledBack, past, ConsulScriptedAnswer.Applied);
        var store = CreateStoreAtStart(handler);

        var created = await store.CreateExpiringAsync(
            ExpiringWrite,
            TestContext.Current.CancellationToken
        );

        Assert.True(created);
    }

    [Fact]
    public async Task CreateExpiringAsync_KeyPastItsDeadline_ReplacesItWithADeleteCasOfItsIndex()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var past = StoredWith(PastDeadline);
        var handler = new ConsulScriptedHandler(rolledBack, past, ConsulScriptedAnswer.Applied);
        var store = CreateStoreAtStart(handler);

        await store.CreateExpiringAsync(ExpiringWrite, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(3, requests.Count);
        var operations = requests[2].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[0].Verb);
        Assert.Equal(WrittenIndex, operations[0].Index);
    }

    [Fact]
    public async Task CreateExpiringAsync_KeyGoneBeforeTheRead_CreatesItOnTheNextAttempt()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(
            rolledBack,
            ConsulScriptedAnswer.NotFound,
            ConsulScriptedAnswer.Applied
        );
        var store = CreateStoreAtStart(handler);

        var created = await store.CreateExpiringAsync(
            ExpiringWrite,
            TestContext.Current.CancellationToken
        );

        Assert.True(created);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task CreateExpiringAsync_KeyRewrittenBeforeTheReplace_ReturnsFalse()
    {
        var rolledBack = ConsulScriptedAnswer.RolledBack(0);
        var past = StoredWith(PastDeadline);
        var live = StoredWith(WrittenDeadline);
        var handler = new ConsulScriptedHandler(rolledBack, past, rolledBack, rolledBack, live);
        var store = CreateStoreAtStart(handler);

        var created = await store.CreateExpiringAsync(
            ExpiringWrite,
            TestContext.Current.CancellationToken
        );

        Assert.False(created);
    }

    #endregion
}
