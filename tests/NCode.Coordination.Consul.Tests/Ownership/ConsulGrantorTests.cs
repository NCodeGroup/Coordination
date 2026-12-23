// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Ownership.Tests;

public sealed class ConsulGrantorTests : IDisposable
{
    private const string SessionText = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string GrantPath = "ncode-coordination/prod/ttcell/_l/tres/";

    private const string KeyspacePath = "ncode-coordination/prod/ttcell/";

    private const string MarkerPath =
        "ncode-coordination/prod/ttcell/_a/0ddbea7d-4e4a-8513-5874-b4f82890d678/";

    private const string OtherPath = "ncode-coordination/prod/ttcell/_l/tother/";

    private const string ReadRoute = "/v1/kv/ncode-coordination/prod/ttcell/_l/tres/?consistent";

    private const string OtherSessionText = "1a5b9365-3088-a869-c00d-e43ed5a0143e";

    private const string GrantName = "grant";

    private const string BoundRenewalMessage =
        "A grant bound to a session lives as its session does, so it is never renewed.";

    private const ulong StoredIndex = 7;

    private const ulong CreatedIndex = 9;

    private const ulong NoDeadline = 0;

    private const ulong PastDeadline = 1_767_225_599_000;

    private const ulong LiveDeadline = 1_767_229_200_000;

    private const ulong WrittenDeadline = 1_767_225_660_000;

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static Keyspace OtherKeyspace { get; } = new("prod", "other");

    private static CoordinationKey Resource { get; } = Keyspace.CreateKey("res");

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static long Now { get; } = Start.ToUnixTimeMilliseconds();

    private static TimeSpan Minute { get; } = TimeSpan.FromMinutes(1);

    private static TimeToLive TimeToLive { get; } = new(Minute);

    private static SessionId Session { get; } = new(Keyspace, SessionText);

    private static SessionId OtherKeyspaceSession { get; } = new(OtherKeyspace, SessionText);

    private static LeaseTerms Expiring { get; } = LeaseTerms.ForTimeToLive(TimeToLive);

    private static LeaseTerms Bound { get; } = LeaseTerms.ForSession(Session);

    private static OwnerToken Owner { get; } = new("own1");

    private static OwnerToken OtherOwner { get; } = new("own2");

    private static FencingToken Token { get; } = new((long)StoredIndex);

    private static byte[] Value { get; } =
        ConsulStates.WriteGrant(Resource, Owner, ReadOnlyMemory<byte>.Empty);

    private static byte[] Data { get; } = "node-a"u8.ToArray();

    private static byte[] ValueWithData { get; } = ConsulStates.WriteGrant(Resource, Owner, Data);

    private static ConsulKeys Keys { get; } = new(ConsulTestScope.KeyPrefix);

    private static long WrittenBucket { get; } = ConsulDeadline.BucketOf(WrittenDeadline);

    private static string EntryPath { get; } =
        ConsulKeys.ForExpiryEntry(KeyspacePath, WrittenBucket, GrantPath);

    private static string RegistrationPath { get; } = Keys.ForRegistration(KeyspacePath);

    private static ConsulHeldGrant Held { get; } =
        new()
        {
            Resource = Resource,
            Path = GrantPath,
            Token = Token,
            Owner = Owner,
        };

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private static ConsulScriptedAnswer Created()
    {
        var entry = new ConsulKvEntry { Key = GrantPath, CreateIndex = CreatedIndex };

        return ConsulScriptedAnswer.AppliedWith(entry);
    }

    private static ConsulScriptedAnswer Stored(ulong deadline, byte[] value)
    {
        var entry = new ConsulKvEntry
        {
            Key = GrantPath,
            Value = value,
            Flags = deadline,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulScriptedAnswer StoredFor(string session, OwnerToken owner)
    {
        var value = ConsulStates.WriteGrant(Resource, owner, ReadOnlyMemory<byte>.Empty);
        var entry = new ConsulKvEntry
        {
            Key = GrantPath,
            Value = value,
            Session = session,
            CreateIndex = StoredIndex,
            ModifyIndex = StoredIndex,
        };

        return ConsulScriptedAnswer.Stored(entry);
    }

    private static ConsulGrantAttempt AttemptOf(ConsulKvEntry? stored) =>
        new()
        {
            Path = GrantPath,
            Now = Now,
            Stored = stored,
        };

    private static ConsulGrantWrite Prepare(ConsulGrantor grantor, LeaseTerms terms) =>
        grantor.Prepare(Resource, terms, Owner)
        ?? throw new InvalidOperationException("The grant has a session that has ended.");

    private ConsulGrantor CreateGrantor(ConsulScriptedHandler handler)
    {
        var time = new FakeTimeProvider(Start);
        var store = ConsulScriptedServers.CreateStore(Scope, handler, time);

        return new ConsulGrantor(store);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStore_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulGrantor(null!));

        Assert.Equal("store", exception.ParamName);
    }

    #endregion

    #region CheckRenewable Tests

    [Fact]
    public void CheckRenewable_TermsOfATimeToLive_Passes()
    {
        var exception = Record.Exception(() => ConsulGrantor.CheckRenewable(Expiring, GrantName));

        Assert.Null(exception);
    }

    [Fact]
    public void CheckRenewable_TermsOfASession_ThrowsForTheParameter()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulGrantor.CheckRenewable(Bound, GrantName)
        );

        Assert.Equal(GrantName, exception.ParamName);
    }

    [Fact]
    public void CheckRenewable_TermsOfASession_ThrowsTheBoundRenewalMessage()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulGrantor.CheckRenewable(Bound, GrantName)
        );

        Assert.StartsWith(BoundRenewalMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckRenewable_NullTerms_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulGrantor.CheckRenewable(null!, GrantName)
        );

        Assert.Equal("terms", exception.ParamName);
    }

    #endregion

    #region Prepare Tests

    [Fact]
    public void Prepare_NullResource_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            grantor.Prepare(null!, Expiring, Owner)
        );

        Assert.Equal("resource", exception.ParamName);
    }

    [Fact]
    public void Prepare_NullTerms_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            grantor.Prepare(Resource, null!, Owner)
        );

        Assert.Equal("terms", exception.ParamName);
    }

    [Fact]
    public void Prepare_NullOwner_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            grantor.Prepare(Resource, Expiring, null!)
        );

        Assert.Equal("owner", exception.ParamName);
    }

    [Fact]
    public void Prepare_SessionOfAnotherKeyspace_ReturnsNull()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);
        var terms = LeaseTerms.ForSession(OtherKeyspaceSession);

        var write = grantor.Prepare(Resource, terms, Owner);

        Assert.Null(write);
    }

    [Fact]
    public void Prepare_Terms_PublishesNoData()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var write = Prepare(grantor, Bound);

        Assert.True(write.Data.IsEmpty);
    }

    [Fact]
    public void Prepare_Terms_NamesTheKeyspacesPath()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var write = Prepare(grantor, Expiring);

        Assert.Equal(KeyspacePath, write.KeyspacePath);
    }

    #endregion

    #region CreateAsync Tests

    [Fact]
    public async Task CreateAsync_NullWrite_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);
        var attempt = AttemptOf(null);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.CreateAsync(null!, attempt, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("write", exception.ParamName);
    }

    [Fact]
    public async Task CreateAsync_NullAttempt_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.CreateAsync(write, null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("attempt", exception.ParamName);
    }

    [Fact]
    public async Task CreateAsync_Applied_ReturnsAcquiredWithTheCreateIndexAsTheFencingToken()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        var outcome = await grantor.CreateAsync(
            write,
            attempt,
            TestContext.Current.CancellationToken
        );

        var expected = new FencingToken((long)CreatedIndex);
        Assert.Equal((true, LeaseAcquireStatus.Acquired, expected), outcome);
    }

    [Fact]
    public async Task CreateAsync_AbsentKey_ChecksThatTheKeyIsAbsent()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[0].Verb);
        Assert.Equal(GrantPath, operations[0].Key);
    }

    [Fact]
    public async Task CreateAsync_TimeToLive_WritesTheDeadlineInTheFlags()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[1].Verb);
        Assert.Equal(WrittenDeadline, operations[1].Flags);
    }

    [Fact]
    public async Task CreateAsync_TimeToLive_WritesTheExpiryEntryAndTheKeyspacesRegistration()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(4, operations.Length);
        Assert.Equal(EntryPath, operations[2].Key);
        Assert.Equal(NoDeadline, operations[2].Flags);
        Assert.Equal(RegistrationPath, operations[3].Key);
        Assert.Equal(NoDeadline, operations[3].Flags);
    }

    [Fact]
    public async Task CreateAsync_Session_ChecksThatTheSessionHoldsItsMarkerFirst()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckSession, operations[0].Verb);
        Assert.Equal(MarkerPath, operations[0].Key);
        Assert.Equal(SessionText, operations[0].Session);
    }

    [Fact]
    public async Task CreateAsync_Session_LocksTheKeyWithTheSessionWithoutADeadline()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(3, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[2].Verb);
        Assert.Equal(SessionText, operations[2].Session);
        Assert.Equal(NoDeadline, operations[2].Flags);
    }

    [Fact]
    public async Task CreateAsync_TimeToLive_WritesTheResourceAndTheOwnerInTheValue()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(Value, operations[1].Value);
    }

    [Fact]
    public async Task CreateAsync_Session_LocksTheResourceAndTheOwnerInTheValue()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(Value, operations[2].Value);
    }

    [Fact]
    public async Task CreateAsync_GrantThatPublishesData_WritesTheDataInTheValue()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var prepared = Prepare(grantor, Expiring);
        var write = prepared with { Data = Data };
        var attempt = AttemptOf(null);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(ValueWithData, operations[1].Value);
    }

    [Fact]
    public async Task CreateAsync_KeyPastItsDeadline_ReplacesItWithADeleteCasOfItsIndex()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var stored = new ConsulKvEntry { Key = GrantPath, ModifyIndex = StoredIndex };
        var attempt = AttemptOf(stored);

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[0].Verb);
        Assert.Equal(StoredIndex, operations[0].Index);
    }

    [Fact]
    public async Task CreateAsync_ChecksAndWritesOfOtherKeys_PutsThemAroundTheKeysCheckBeforeItsWrite()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);
        var check = ConsulOperations.CheckIndex(OtherPath, StoredIndex);
        var other = ConsulOperations.Set(OtherPath, Value, NoDeadline);
        var attempt = new ConsulGrantAttempt
        {
            Path = GrantPath,
            Now = Now,
            Checks = [check],
            Writes = [other],
        };

        await grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken);

        var operations = handler.Requests[0].KvOperations();
        Assert.Equal(5, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[1].Verb);
        Assert.Equal(ConsulTxnKv.Verbs.CheckNotExists, operations[2].Verb);
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[3].Verb);
        Assert.Equal(ConsulTxnKv.Verbs.Lock, operations[4].Verb);
    }

    [Fact]
    public async Task CreateAsync_SessionEnded_ReturnsSessionEnded()
    {
        var ended = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(ended);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);
        var attempt = AttemptOf(null);

        var outcome = await grantor.CreateAsync(
            write,
            attempt,
            TestContext.Current.CancellationToken
        );

        Assert.Equal((true, LeaseAcquireStatus.SessionEnded, (FencingToken?)null), outcome);
    }

    [Fact]
    public async Task CreateAsync_LockRefused_ReturnsHeld()
    {
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(refused, ConsulScriptedAnswer.NotFound);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);
        var attempt = AttemptOf(null);

        var outcome = await grantor.CreateAsync(
            write,
            attempt,
            TestContext.Current.CancellationToken
        );

        Assert.Equal((true, LeaseAcquireStatus.Held, (FencingToken?)null), outcome);
    }

    [Fact]
    public async Task CreateAsync_KeysCheckFailed_ReturnsUndecided()
    {
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(changed);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        var (done, _, _) = await grantor.CreateAsync(
            write,
            attempt,
            TestContext.Current.CancellationToken
        );

        Assert.False(done);
    }

    [Fact]
    public async Task CreateAsync_AppliedWithoutAnIndex_ThrowsUnavailableOutcomeUnknownWithTheNoIndexMessage()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);
        var attempt = AttemptOf(null);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            grantor.CreateAsync(write, attempt, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.Equal(ConsulGrants.NoIndexMessage, exception.Message);
    }

    #endregion

    #region AcquireAsync Tests

    [Fact]
    public async Task AcquireAsync_NullWrite_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.AcquireAsync(null!, GrantPath, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("write", exception.ParamName);
    }

    [Fact]
    public async Task AcquireAsync_NullPath_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.AcquireAsync(write, null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("path", exception.ParamName);
    }

    [Fact]
    public async Task AcquireAsync_FreeKey_ReadsItConsistentlyFirst()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        await grantor.AcquireAsync(write, GrantPath, TestContext.Current.CancellationToken);

        var requests = handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.Equal(ReadRoute, requests[0].Target);
    }

    [Fact]
    public async Task AcquireAsync_FreeKey_ReturnsTheGrantItCreated()
    {
        var created = Created();
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        var expected = new FencingToken((long)CreatedIndex);
        Assert.Equal(LeaseAcquireStatus.Acquired, outcome.Status);
        Assert.Equal(expected, outcome.Token);
        Assert.Equal(Owner, outcome.Owner);
        Assert.Null(outcome.Holder);
    }

    [Fact]
    public async Task AcquireAsync_KeyPastItsDeadline_ReplacesItWithADeleteCasOfItsIndex()
    {
        var past = Stored(PastDeadline, Value);
        var created = Created();
        var handler = new ConsulScriptedHandler(past, created);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        await grantor.AcquireAsync(write, GrantPath, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[0].Verb);
        Assert.Equal(StoredIndex, operations[0].Index);
    }

    [Fact]
    public async Task AcquireAsync_LiveKey_ReturnsHeldWithoutATransaction()
    {
        var live = Stored(LiveDeadline, Value);
        var handler = new ConsulScriptedHandler(live);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        Assert.Same(ConsulGrantOutcome.Held, outcome);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task AcquireAsync_KeyThatAnotherSessionHolds_ReturnsHeld()
    {
        var held = StoredFor(OtherSessionText, OtherOwner);
        var handler = new ConsulScriptedHandler(held);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        Assert.Same(ConsulGrantOutcome.Held, outcome);
    }

    [Fact]
    public async Task AcquireAsync_KeyThatTheSessionHolds_ReturnsTheGrantItHolds()
    {
        var held = StoredFor(SessionText, OtherOwner);
        var handler = new ConsulScriptedHandler(held);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(LeaseAcquireStatus.Acquired, outcome.Status);
        Assert.Equal(Token, outcome.Token);
        Assert.Equal(OtherOwner, outcome.Owner);
        Assert.NotNull(outcome.Holder);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task AcquireAsync_SessionEnded_ReturnsSessionEnded()
    {
        var ended = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, ended);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        Assert.Same(ConsulGrantOutcome.SessionEnded, outcome);
    }

    [Fact]
    public async Task AcquireAsync_LockRefused_ReturnsHeld()
    {
        var refused = ConsulScriptedAnswer.RolledBack(2);
        var handler = new ConsulScriptedHandler(
            ConsulScriptedAnswer.NotFound,
            refused,
            ConsulScriptedAnswer.NotFound
        );
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Bound);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        Assert.Same(ConsulGrantOutcome.Held, outcome);
    }

    [Fact]
    public async Task AcquireAsync_KeyCreatedBeforeTheWrite_ReadsItAgain()
    {
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var live = Stored(LiveDeadline, Value);
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound, changed, live);
        var grantor = CreateGrantor(handler);
        var write = Prepare(grantor, Expiring);

        var outcome = await grantor.AcquireAsync(
            write,
            GrantPath,
            TestContext.Current.CancellationToken
        );

        Assert.Same(ConsulGrantOutcome.Held, outcome);
        Assert.Equal(3, handler.Requests.Count);
    }

    #endregion

    #region RenewAsync Tests

    [Fact]
    public async Task RenewAsync_NullGrant_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.RenewAsync(null!, TimeToLive, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_NullTimeToLive_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.RenewAsync(Held, null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("timeToLive", exception.ParamName);
    }

    [Fact]
    public async Task RenewAsync_AbsentKey_ReturnsFalse()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var grantor = CreateGrantor(handler);

        var renewed = await grantor.RenewAsync(
            Held,
            TimeToLive,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
    }

    [Fact]
    public async Task RenewAsync_KeyPastItsDeadline_ReturnsFalse()
    {
        var past = Stored(PastDeadline, Value);
        var handler = new ConsulScriptedHandler(past);
        var grantor = CreateGrantor(handler);

        var renewed = await grantor.RenewAsync(
            Held,
            TimeToLive,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
    }

    [Fact]
    public async Task RenewAsync_KeyOfAnotherOwner_ReturnsFalse()
    {
        var value = ConsulStates.WriteGrant(Resource, OtherOwner, ReadOnlyMemory<byte>.Empty);
        var other = Stored(LiveDeadline, value);
        var handler = new ConsulScriptedHandler(other);
        var grantor = CreateGrantor(handler);

        var renewed = await grantor.RenewAsync(
            Held,
            TimeToLive,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
    }

    [Fact]
    public async Task RenewAsync_KeyOfTheGrant_ReturnsTrue()
    {
        var live = Stored(LiveDeadline, Value);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        var renewed = await grantor.RenewAsync(
            Held,
            TimeToLive,
            TestContext.Current.CancellationToken
        );

        Assert.True(renewed);
    }

    [Fact]
    public async Task RenewAsync_KeyOfTheGrant_ChecksTheIndexReadFirst()
    {
        var live = Stored(LiveDeadline, Value);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        await grantor.RenewAsync(Held, TimeToLive, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(StoredIndex, operations[0].Index);
    }

    [Fact]
    public async Task RenewAsync_KeyOfTheGrant_WritesTheNewDeadlineWithItsExpiryEntry()
    {
        var live = Stored(LiveDeadline, Value);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        await grantor.RenewAsync(Held, TimeToLive, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(4, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[1].Verb);
        Assert.Equal(WrittenDeadline, operations[1].Flags);
        Assert.Equal(EntryPath, operations[2].Key);
        Assert.Equal(NoDeadline, operations[2].Flags);
        Assert.Equal(RegistrationPath, operations[3].Key);
        Assert.Equal(NoDeadline, operations[3].Flags);
    }

    [Fact]
    public async Task RenewAsync_KeyOfTheGrant_WritesTheValueItRead()
    {
        var live = Stored(LiveDeadline, ValueWithData);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        await grantor.RenewAsync(Held, TimeToLive, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ValueWithData, operations[1].Value);
    }

    [Fact]
    public async Task RenewAsync_KeyReleasedBeforeTheWrite_ReturnsFalse()
    {
        var live = Stored(LiveDeadline, Value);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(live, changed, ConsulScriptedAnswer.NotFound);
        var grantor = CreateGrantor(handler);

        var renewed = await grantor.RenewAsync(
            Held,
            TimeToLive,
            TestContext.Current.CancellationToken
        );

        Assert.False(renewed);
    }

    #endregion

    #region ReleaseAsync Tests

    [Fact]
    public async Task ReleaseAsync_NullGrant_Throws()
    {
        var handler = new ConsulScriptedHandler();
        var grantor = CreateGrantor(handler);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            grantor.ReleaseAsync(null!, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal("grant", exception.ParamName);
    }

    [Fact]
    public async Task ReleaseAsync_AbsentKey_ReturnsFalse()
    {
        var handler = new ConsulScriptedHandler(ConsulScriptedAnswer.NotFound);
        var grantor = CreateGrantor(handler);

        var released = await grantor.ReleaseAsync(Held, TestContext.Current.CancellationToken);

        Assert.False(released);
    }

    [Fact]
    public async Task ReleaseAsync_KeyOfTheGrant_ReturnsTrue()
    {
        var live = Stored(NoDeadline, Value);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        var released = await grantor.ReleaseAsync(Held, TestContext.Current.CancellationToken);

        Assert.True(released);
    }

    [Fact]
    public async Task ReleaseAsync_KeyOfTheGrant_ChecksTheIndexReadFirst()
    {
        var live = Stored(NoDeadline, Value);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        await grantor.ReleaseAsync(Held, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, operations[0].Verb);
        Assert.Equal(StoredIndex, operations[0].Index);
    }

    [Fact]
    public async Task ReleaseAsync_KeyOfTheGrant_DeletesTheKeyAfterTheCheck()
    {
        var live = Stored(NoDeadline, Value);
        var handler = new ConsulScriptedHandler(live, ConsulScriptedAnswer.Applied);
        var grantor = CreateGrantor(handler);

        await grantor.ReleaseAsync(Held, TestContext.Current.CancellationToken);

        var operations = handler.Requests[1].KvOperations();
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, operations[1].Verb);
        Assert.Equal(GrantPath, operations[1].Key);
    }

    [Fact]
    public async Task ReleaseAsync_KeyReleasedBeforeTheDelete_ReturnsFalse()
    {
        var live = Stored(NoDeadline, Value);
        var changed = ConsulScriptedAnswer.RolledBack(0);
        var handler = new ConsulScriptedHandler(live, changed, ConsulScriptedAnswer.NotFound);
        var grantor = CreateGrantor(handler);

        var released = await grantor.ReleaseAsync(Held, TestContext.Current.CancellationToken);

        Assert.False(released);
    }

    #endregion
}
