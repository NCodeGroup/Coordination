// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Logging;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Tests.Servers;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;
using static NCode.Coordination.Consul.Tests.Servers.ConsulTestScope;

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulSweepTests(ConsulServers servers) : IDisposable
{
    // The routes that the scripted handlers answer, under the prefix p/ and its keyspaces p/prod/ and p/test/.
    private const string RegistryRoute = "/v1/kv/p/_x/?recurse&consistent";

    private const string ProdBucketsRoute = "/v1/kv/p/prod/_x/?keys&separator=/";

    private const string TestBucketsRoute = "/v1/kv/p/test/_x/?keys&separator=/";

    private const string TransactionRoute = "/v1/txn";

    // The set p/prod/_s/tset/ of the scripted keyspace, and its members m1 and m2.
    private const string SetPath = "p/prod/_s/tset/";

    private const string SetRoute = "/v1/kv/p/prod/_s/tset/?consistent";

    private const string FirstMemberPath = "p/prod/_s/tset/_/tm1/";

    private const string SecondMemberPath = "p/prod/_s/tset/_/tm2/";

    private const string FirstMemberRoute = "/v1/kv/p/prod/_s/tset/_/tm1/?consistent";

    private const string SecondMemberRoute = "/v1/kv/p/prod/_s/tset/_/tm2/?consistent";

    // A record p/prod/_r/ta/ of the scripted keyspace, which isn't a set's member.
    private const string RecordPath = "p/prod/_r/ta/";

    private const string RecordRoute = "/v1/kv/p/prod/_r/ta/?consistent";

    // A deadline in the scripted bucket 10, long past at the scripted clock's start.
    private const ulong PastFlags = 5_000;

    private static DateTimeOffset Start { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static TimeSpan Short { get; } = TimeSpan.FromSeconds(2);

    private static TimeSpan Long { get; } = TimeSpan.FromSeconds(60);

    private static TimeSpan BeforeBucket { get; } = TimeSpan.FromSeconds(1);

    private static TimeSpan AfterBucket { get; } = TimeSpan.FromSeconds(11);

    private static TimeSpan WaitLimit { get; } = TimeSpan.FromSeconds(10);

    private static byte[] AppliedBody { get; } =
        Encoding.UTF8.GetBytes(ConsulScriptedAnswer.AppliedBody);

    private ConsulTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private sealed record Setup(
        ConsulServer Server,
        ConsulKeys Keys,
        ConsulExpiryIndex Index,
        FakeTimeProvider Time,
        ConsulSweep Sweep,
        string KeyspacePath,
        string KeyPath
    );

    private Setup CreateSetup(string release)
    {
        var single = servers.Single(release);
        var id = Guid.NewGuid().ToString("N");
        var prefix = $"{KeyPrefix}sweep-{id}/";
        var settings = new ConsulSettings(single.Address, prefix) { Token = ConsulCluster.Token };
        var transport = ConsulTransport.Create();
        Scope.Own(transport);
        var server = new ConsulServer(transport, settings);
        var keys = new ConsulKeys(prefix);
        var index = new ConsulExpiryIndex(keys);
        var time = new FakeTimeProvider(Start);
        var sweep = new ConsulSweep(server, keys, time, NullLogger<ConsulSweep>.Instance);
        var keyspace = new Keyspace("prod");
        var keyspacePath = keys.ForKeyspace(keyspace);
        var key = keyspace.CreateKey("a");
        var keyPath = keys.ForKey(key, ConsulKeys.Records);

        return new Setup(server, keys, index, time, sweep, keyspacePath, keyPath);
    }

    private static ulong DeadlineAfter(Setup setup, TimeSpan duration)
    {
        var now = ConsulDeadline.Now(setup.Time);
        var timeToLive = new TimeToLive(duration);

        return ConsulDeadline.From(now, timeToLive);
    }

    private static ValueTask WriteAsync(
        Setup setup,
        ulong deadline,
        CancellationToken cancellationToken
    ) => WriteAsync(setup, setup.KeyPath, deadline, cancellationToken);

    private static async ValueTask WriteAsync(
        Setup setup,
        string keyPath,
        ulong deadline,
        CancellationToken cancellationToken
    )
    {
        var key = new ConsulTxnKv
        {
            Verb = ConsulTxnKv.Verbs.Set,
            Key = keyPath,
            Value = [1],
            Flags = deadline,
        };
        List<ConsulTxnKv> operations = [key];
        var expiring = new ConsulExpiringKey(setup.KeyspacePath, keyPath, deadline);
        setup.Index.AddEntries(operations, expiring);

        var outcome = await setup.Server.TransactAsync(operations, cancellationToken);

        Assert.True(outcome.Applied);
        setup.Index.MarkRegistered(setup.KeyspacePath);
    }

    private static async ValueTask<int> CountAsync(
        Setup setup,
        string path,
        bool recurse,
        CancellationToken cancellationToken
    )
    {
        var read = new ConsulRead { Recurse = recurse, Consistent = true };
        var found = await setup.Server.ReadAsync(path, read, cancellationToken);

        return found.Entries.Length;
    }

    private static string EntryPathOf(Setup setup, ulong deadline)
    {
        var bucket = ConsulDeadline.BucketOf(deadline);

        return ConsulKeys.ForExpiryEntry(setup.KeyspacePath, bucket, setup.KeyPath);
    }

    private ConsulSweep CreateScriptedSweep(ScriptedHandler handler, ILogger<ConsulSweep> logger)
    {
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = ConsulTransport.FromHostClient(client);
        Scope.Own(transport);
        Scope.Own(client);
        var address = new Uri("http://127.0.0.1:8500/");
        var settings = new ConsulSettings(address, "p/");
        var server = new ConsulServer(transport, settings);
        var keys = new ConsulKeys("p/");
        var time = new FakeTimeProvider(Start);

        return new ConsulSweep(server, keys, time, logger);
    }

    private static HttpResponseMessage Answer(
        byte[] body,
        HttpStatusCode status = HttpStatusCode.OK
    )
    {
        var content = new ByteArrayContent(body);

        return new HttpResponseMessage(status) { Content = content };
    }

    private static ConsulKvEntry Entry(string key, string value, ulong modifyIndex)
    {
        var bytes = Encoding.UTF8.GetBytes(value);

        return new ConsulKvEntry
        {
            Key = key,
            Value = bytes,
            ModifyIndex = modifyIndex,
        };
    }

    private static byte[] EntriesBody(List<ConsulKvEntry> entries)
    {
        var array = entries.ToArray();

        return JsonSerializer.SerializeToUtf8Bytes(
            array,
            ConsulJsonContext.Default.ConsulKvEntryArray
        );
    }

    private static byte[] RegistryBody(params IEnumerable<string> keyspacePaths)
    {
        var keys = new ConsulKeys("p/");
        List<ConsulKvEntry> entries = [];
        foreach (var keyspacePath in keyspacePaths)
        {
            var registration = keys.ForRegistration(keyspacePath);
            var entry = Entry(registration, keyspacePath, 1);
            entries.Add(entry);
        }

        return EntriesBody(entries);
    }

    private static byte[] NamesBody(string name)
    {
        string[] names = [name];

        return JsonSerializer.SerializeToUtf8Bytes(names, ConsulJsonContext.Default.StringArray);
    }

    private static ConsulTxnOperation[] ReadOperations(byte[] body)
    {
        var info = ConsulJsonContext.Default.ConsulTxnOperationArray;
        var operations = JsonSerializer.Deserialize(body, info);

        return operations
            ?? throw new InvalidOperationException("The request holds no operations.");
    }

    private static ScriptedHandler BucketHandler(
        List<ConsulKvEntry> entries,
        Func<string, HttpResponseMessage?> answer,
        Func<string, CancellationToken, ValueTask>? hold = null
    )
    {
        // The registry names the keyspace p/prod/, whose one bucket, 10, holds the entries; the test answers every
        // other request, and a request it gives no answer fails.
        var registryBody = RegistryBody("p/prod/");
        var namesBody = NamesBody("p/prod/_x/10/");
        var bucketBody = EntriesBody(entries);

        return new ScriptedHandler(
            request =>
            {
                var target = request.RequestUri?.PathAndQuery ?? string.Empty;
                if (target == RegistryRoute)
                {
                    return Answer(registryBody);
                }

                if (target == ProdBucketsRoute)
                {
                    return Answer(namesBody);
                }

                if (target == "/v1/kv/p/prod/_x/10/?recurse&consistent")
                {
                    return Answer(bucketBody);
                }

                return answer(target)
                    ?? throw new InvalidOperationException(
                        $"The test scripted no answer for {target}."
                    );
            },
            hold
        );
    }

    private async ValueTask<List<SeenRequest>> SweepAbsentKeysAsync(
        int count,
        CancellationToken cancellationToken
    )
    {
        const string keyspacePath = "p/prod/";
        var entries = new List<ConsulKvEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var keyPath = string.Create(CultureInfo.InvariantCulture, $"p/prod/_r/t{index}/");
            var entryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, keyPath);
            var entry = Entry(entryPath, keyPath, 5);
            entries.Add(entry);
        }

        var handler = BucketHandler(entries, target =>
        {
            if (target.StartsWith("/v1/kv/p/prod/_r/", StringComparison.Ordinal))
            {
                return Answer([], HttpStatusCode.NotFound);
            }

            if (target == TransactionRoute)
            {
                return Answer(AppliedBody);
            }

            return null;
        });
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(cancellationToken);

        return handler.Requests.Where(seen => seen.PathAndQuery == TransactionRoute).ToList();
    }

    private static byte[] MemberBody(string memberPath, ulong modifyIndex)
    {
        var member = new ConsulKvEntry
        {
            Key = memberPath,
            Value = [1],
            Flags = PastFlags,
            ModifyIndex = modifyIndex,
        };

        return EntriesBody([member]);
    }

    private static byte[] CountBody(long count, ulong modifyIndex)
    {
        var key = new Keyspace("prod").CreateKey("set");
        var value = ConsulStates.WriteCount(key, count);
        var stored = new ConsulKvEntry
        {
            Key = SetPath,
            Value = value,
            ModifyIndex = modifyIndex,
        };

        return EntriesBody([stored]);
    }

    private static byte[] UnreadableCountBody()
    {
        var stored = Entry(SetPath, "not json", 9);

        return EntriesBody([stored]);
    }

    // One expired member of the scripted set, at index 7, and the set's key at index 9.
    private static ScriptedHandler CreateCountedMemberHandler()
    {
        var entries = MemberEntries(FirstMemberPath);
        var firstBody = MemberBody(FirstMemberPath, 7);
        var countBody = CountBody(5, 9);
        var handler = BucketHandler(entries, target =>
        {
            return target switch
            {
                FirstMemberRoute => Answer(firstBody),
                SetRoute => Answer(countBody),
                TransactionRoute => Answer(AppliedBody),
                _ => null,
            };
        });

        return handler;
    }

    private static List<ConsulKvEntry> MemberEntries(params IEnumerable<string> memberPaths)
    {
        List<ConsulKvEntry> entries = [];
        foreach (var memberPath in memberPaths)
        {
            var entryPath = ConsulKeys.ForExpiryEntry("p/prod/", 10, memberPath);
            var entry = Entry(entryPath, memberPath, 5);
            entries.Add(entry);
        }

        return entries;
    }

    private static ScriptedHandler CancellingHandler(
        CancellationTokenSource source,
        Exception failure
    )
    {
        var registryBody = RegistryBody("p/prod/");

        return new ScriptedHandler(request =>
        {
            var target = request.RequestUri?.PathAndQuery;
            if (target == RegistryRoute)
            {
                return Answer(registryBody);
            }

            if (target == ProdBucketsRoute)
            {
                // The sweep is cancelled while the keyspace's pass runs, and the pass then fails.
                source.Cancel();
                throw failure;
            }

            throw new InvalidOperationException($"The test scripted no answer for {target}.");
        });
    }

    #region SweepAsync Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_BeforeTheDeadline_KeepsTheKeyAndItsEntry(string release)
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        setup.Time.Advance(BeforeBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entryPath = EntryPathOf(setup, deadline);
        var keys = await CountAsync(
            setup,
            setup.KeyPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var entries = await CountAsync(
            setup,
            entryPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(1, keys);
        Assert.Equal(1, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_PastTheDeadlineAndItsBucket_DeletesTheKeyAndItsBucket(
        string release
    )
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var bucket = ConsulDeadline.BucketOf(deadline);
        var bucketPath = ConsulKeys.ForExpiryBucket(setup.KeyspacePath, bucket);
        var keys = await CountAsync(
            setup,
            setup.KeyPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var entries = await CountAsync(
            setup,
            bucketPath,
            recurse: true,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0, keys);
        Assert.Equal(0, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_KeyDeletedBeforeItsDeadline_DeletesOnlyItsEntry(string release)
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        var neighbor = setup.KeyPath + "neighbor/";
        byte[] value = [2];
        var neighborPut = await setup.Server.PutAsync(
            neighbor,
            value,
            TestContext.Current.CancellationToken
        );
        Assert.True(neighborPut);
        var keyDeleted = await setup.Server.DeleteAsync(
            setup.KeyPath,
            TestContext.Current.CancellationToken
        );
        Assert.True(keyDeleted);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entryPath = EntryPathOf(setup, deadline);
        var entries = await CountAsync(
            setup,
            entryPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var neighbors = await CountAsync(
            setup,
            neighbor,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0, entries);
        Assert.Equal(1, neighbors);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_KeyPutAgainWithoutADeadline_KeepsTheKeyAndDeletesItsEntry(
        string release
    )
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        byte[] value = [3];
        var putAgain = await setup.Server.PutAsync(
            setup.KeyPath,
            value,
            TestContext.Current.CancellationToken
        );
        Assert.True(putAgain);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entryPath = EntryPathOf(setup, deadline);
        var keys = await CountAsync(
            setup,
            setup.KeyPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var entries = await CountAsync(
            setup,
            entryPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(1, keys);
        Assert.Equal(0, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_KeyRewrittenWithALaterDeadline_KeepsItsNewEntry(string release)
    {
        var setup = CreateSetup(release);
        var first = DeadlineAfter(setup, Short);
        await WriteAsync(setup, first, TestContext.Current.CancellationToken);
        var second = DeadlineAfter(setup, Long);
        await WriteAsync(setup, second, TestContext.Current.CancellationToken);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var firstPath = EntryPathOf(setup, first);
        var secondPath = EntryPathOf(setup, second);
        var keys = await CountAsync(
            setup,
            setup.KeyPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var firstEntries = await CountAsync(
            setup,
            firstPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var secondEntries = await CountAsync(
            setup,
            secondPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(1, keys);
        Assert.Equal(0, firstEntries);
        Assert.Equal(1, secondEntries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_MoreThanOneTransactionOfEntries_DeletesEveryExpiredKey(
        string release
    )
    {
        var setup = CreateSetup(release);
        var keyspace = new Keyspace("prod");
        var deadline = DeadlineAfter(setup, Short);
        for (var index = 0; index < 40; index++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"k{index}");
            var key = keyspace.CreateKey(name);
            var keyPath = setup.Keys.ForKey(key, ConsulKeys.Records);
            await WriteAsync(setup, keyPath, deadline, TestContext.Current.CancellationToken);
        }

        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var recordsPath = setup.Keys.ForPrimitive(keyspace, ConsulKeys.Records);
        var bucket = ConsulDeadline.BucketOf(deadline);
        var bucketPath = ConsulKeys.ForExpiryBucket(setup.KeyspacePath, bucket);
        var keys = await CountAsync(
            setup,
            recordsPath,
            recurse: true,
            TestContext.Current.CancellationToken
        );
        var entries = await CountAsync(
            setup,
            bucketPath,
            recurse: true,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0, keys);
        Assert.Equal(0, entries);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_EntryThatNamesNoKeyOfTheKeyspace_DeletesOnlyTheEntry(
        string release
    )
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        var liveKey = setup.KeyPath + "live/";
        byte[] liveValue = [2];
        var livePut = await setup.Server.PutAsync(
            liveKey,
            liveValue,
            TestContext.Current.CancellationToken
        );
        Assert.True(livePut);
        var bucket = ConsulDeadline.BucketOf(deadline);
        var elsewherePath = ConsulKeys.ForExpiryEntry(setup.KeyspacePath, bucket, "elsewhere/");
        var elsewhereValue = "elsewhere/"u8.ToArray();
        var elsewherePut = await setup.Server.PutAsync(
            elsewherePath,
            elsewhereValue,
            TestContext.Current.CancellationToken
        );
        Assert.True(elsewherePut);
        var bucketPath = ConsulKeys.ForExpiryBucket(setup.KeyspacePath, bucket);
        var mismatchPath = bucketPath + "mismatch/";
        var mismatchValue = Encoding.UTF8.GetBytes(liveKey);
        var mismatchPut = await setup.Server.PutAsync(
            mismatchPath,
            mismatchValue,
            TestContext.Current.CancellationToken
        );
        Assert.True(mismatchPut);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var entries = await CountAsync(
            setup,
            bucketPath,
            recurse: true,
            TestContext.Current.CancellationToken
        );
        var live = await CountAsync(
            setup,
            liveKey,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0, entries);
        Assert.Equal(1, live);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_RegistryEntryThatRegistersNoKeyspace_IsSkippedAndTheKeyspaceIsStillSwept(
        string release
    )
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        var bogusPath = setup.Keys.ExpiryRegistry + "bogus/";
        var bogusValue = "outside/"u8.ToArray();
        var bogusPut = await setup.Server.PutAsync(
            bogusPath,
            bogusValue,
            TestContext.Current.CancellationToken
        );
        Assert.True(bogusPut);
        var mismatchPath = setup.Keys.ExpiryRegistry + "mismatch/";
        var mismatchValue = Encoding.UTF8.GetBytes(setup.KeyspacePath);
        var mismatchPut = await setup.Server.PutAsync(
            mismatchPath,
            mismatchValue,
            TestContext.Current.CancellationToken
        );
        Assert.True(mismatchPut);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var keys = await CountAsync(
            setup,
            setup.KeyPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var bogus = await CountAsync(
            setup,
            bogusPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var mismatch = await CountAsync(
            setup,
            mismatchPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0, keys);
        Assert.Equal(1, bogus);
        Assert.Equal(1, mismatch);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_NameThatIsNotABucket_IsLeftAlone(string release)
    {
        var setup = CreateSetup(release);
        var deadline = DeadlineAfter(setup, Short);
        await WriteAsync(setup, deadline, TestContext.Current.CancellationToken);
        var buckets = ConsulKeys.ForExpiryBuckets(setup.KeyspacePath);
        var strayPath = buckets + "abc/x/";
        byte[] strayValue = [3];
        var strayPut = await setup.Server.PutAsync(
            strayPath,
            strayValue,
            TestContext.Current.CancellationToken
        );
        Assert.True(strayPut);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var keys = await CountAsync(
            setup,
            setup.KeyPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        var stray = await CountAsync(
            setup,
            strayPath,
            recurse: false,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0, keys);
        Assert.Equal(1, stray);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task SweepAsync_ExpiredMemberOfASet_LowersTheSetsCount(string release)
    {
        var setup = CreateSetup(release);
        var keyspace = new Keyspace("prod");
        var key = keyspace.CreateKey("set");
        var setPath = setup.Keys.ForKey(key, ConsulKeys.Sets);
        var expiring = KeySegment.FromString("m1");
        var staying = KeySegment.FromString("m2");
        var expiringPath = setup.Keys.ForMember(key, ConsulKeys.Sets, expiring);
        var stayingPath = setup.Keys.ForMember(key, ConsulKeys.Sets, staying);
        var count = ConsulStates.WriteCount(key, 2);
        var counted = await setup.Server.PutAsync(
            setPath,
            count,
            TestContext.Current.CancellationToken
        );
        Assert.True(counted);
        var soon = DeadlineAfter(setup, Short);
        var later = DeadlineAfter(setup, Long);
        await WriteAsync(setup, expiringPath, soon, TestContext.Current.CancellationToken);
        await WriteAsync(setup, stayingPath, later, TestContext.Current.CancellationToken);
        setup.Time.Advance(AfterBucket);

        await setup.Sweep.SweepAsync(TestContext.Current.CancellationToken);

        var read = new ConsulRead { Consistent = true };
        var found = await setup.Server.ReadAsync(
            setPath,
            read,
            TestContext.Current.CancellationToken
        );
        var stored = Assert.Single(found.Entries);
        var state = ConsulStates.Read(stored.Value);
        Assert.Equal(1, state.Count);
    }

    [Fact]
    public async Task SweepAsync_TwoExpiredMembersOfOneSet_WritesTheSetsCountOnceAtTheLatestReadIndexLoweredByTwo()
    {
        var entries = MemberEntries(FirstMemberPath, SecondMemberPath);
        var firstBody = MemberBody(FirstMemberPath, 7);
        var secondBody = MemberBody(SecondMemberPath, 8);
        var countBody = CountBody(5, 9);
        var handler = BucketHandler(entries, target =>
        {
            return target switch
            {
                FirstMemberRoute => Answer(firstBody),
                SecondMemberRoute => Answer(secondBody),
                SetRoute => Answer(countBody),
                TransactionRoute => Answer(AppliedBody),
                _ => null,
            };
        });
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var sent = Assert.Single(handler.Requests, seen => seen.PathAndQuery == TransactionRoute);
        var operations = ReadOperations(sent.Body);
        Assert.Equal(7, operations.Length);
        var write = operations[6].Kv;
        Assert.NotNull(write);
        Assert.Equal(ConsulTxnKv.Verbs.Cas, write.Verb);
        Assert.Equal(SetPath, write.Key);
        Assert.Equal(9UL, write.Index);
        var state = ConsulStates.Read(write.Value);
        Assert.Equal(3, state.Count);
    }

    [Fact]
    public async Task SweepAsync_ExpiredMemberOfASetWithoutACount_DeletesTheMemberAlone()
    {
        var entries = MemberEntries(FirstMemberPath);
        var firstBody = MemberBody(FirstMemberPath, 7);
        var handler = BucketHandler(entries, target =>
        {
            return target switch
            {
                FirstMemberRoute => Answer(firstBody),
                SetRoute => Answer([], HttpStatusCode.NotFound),
                TransactionRoute => Answer(AppliedBody),
                _ => null,
            };
        });
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var sent = Assert.Single(handler.Requests, seen => seen.PathAndQuery == TransactionRoute);
        var operations = ReadOperations(sent.Body);
        Assert.Equal(2, operations.Length);
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, operations[0].Kv?.Verb);
    }

    [Fact]
    public async Task SweepAsync_ExpiredMemberOfASetWithACount_ChecksTheMembersIndexFirst()
    {
        var handler = CreateCountedMemberHandler();
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var sent = Assert.Single(handler.Requests, seen => seen.PathAndQuery == TransactionRoute);
        var operations = ReadOperations(sent.Body);
        var check = operations[0].Kv;
        Assert.NotNull(check);
        Assert.Equal(ConsulTxnKv.Verbs.CheckIndex, check.Verb);
        Assert.Equal(FirstMemberPath, check.Key);
        Assert.Equal(7UL, check.Index);
    }

    [Fact]
    public async Task SweepAsync_ExpiredMemberOfASetWithACount_DeletesTheMemberAfterTheCheck()
    {
        var handler = CreateCountedMemberHandler();
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var sent = Assert.Single(handler.Requests, seen => seen.PathAndQuery == TransactionRoute);
        var operations = ReadOperations(sent.Body);
        var deleted = operations[1].Kv;
        Assert.NotNull(deleted);
        Assert.Equal(ConsulTxnKv.Verbs.Delete, deleted.Verb);
        Assert.Equal(FirstMemberPath, deleted.Key);
    }

    [Fact]
    public async Task SweepAsync_TwoExpiredMembersOfOneSet_ReadsTheSetsKeyOnce()
    {
        var entries = MemberEntries(FirstMemberPath, SecondMemberPath);
        var firstBody = MemberBody(FirstMemberPath, 7);
        var secondBody = MemberBody(SecondMemberPath, 8);
        var countBody = CountBody(5, 9);
        var handler = BucketHandler(entries, target =>
        {
            return target switch
            {
                FirstMemberRoute => Answer(firstBody),
                SecondMemberRoute => Answer(secondBody),
                SetRoute => Answer(countBody),
                TransactionRoute => Answer(AppliedBody),
                _ => null,
            };
        });
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        Assert.Single(handler.Requests, seen => seen.PathAndQuery == SetRoute);
    }

    [Fact]
    public async Task SweepAsync_SetKeyTheProviderDidNotWrite_SendsEveryExpiredEntryWithoutACountWrite()
    {
        var entries = MemberEntries(FirstMemberPath);
        var recordEntryPath = ConsulKeys.ForExpiryEntry("p/prod/", 10, RecordPath);
        var recordEntry = Entry(recordEntryPath, RecordPath, 6);
        entries.Add(recordEntry);
        var firstBody = MemberBody(FirstMemberPath, 7);
        var countBody = UnreadableCountBody();
        var handler = BucketHandler(entries, target =>
        {
            return target switch
            {
                FirstMemberRoute => Answer(firstBody),
                SetRoute => Answer(countBody),
                RecordRoute => Answer([], HttpStatusCode.NotFound),
                TransactionRoute => Answer(AppliedBody),
                _ => null,
            };
        });
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var sent = Assert.Single(handler.Requests, seen => seen.PathAndQuery == TransactionRoute);
        var operations = ReadOperations(sent.Body);
        Assert.Equal(4, operations.Length);
    }

    [Fact]
    public async Task SweepAsync_SetKeyTheProviderDidNotWrite_LogsSweepCountUnreadable()
    {
        var entries = MemberEntries(FirstMemberPath);
        var firstBody = MemberBody(FirstMemberPath, 7);
        var countBody = UnreadableCountBody();
        var handler = BucketHandler(entries, target =>
        {
            return target switch
            {
                FirstMemberRoute => Answer(firstBody),
                SetRoute => Answer(countBody),
                TransactionRoute => Answer(AppliedBody),
                _ => null,
            };
        });
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal(EventIds.SweepCountUnreadable, record.Id.Id);
        Assert.IsType<CoordinationException>(record.Exception);
    }

    [Fact]
    public async Task SweepAsync_RefusedBatch_SendsEachEntryAlone()
    {
        const string keyspacePath = "p/prod/";
        const string firstKeyPath = "p/prod/_r/ta/";
        const string secondKeyPath = "p/prod/_r/tb/";
        var firstEntryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, firstKeyPath);
        var secondEntryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, secondKeyPath);
        var firstEntry = Entry(firstEntryPath, firstKeyPath, 5);
        var secondEntry = Entry(secondEntryPath, secondKeyPath, 6);
        var refusedBody =
            """{"Results":null,"Errors":[{"OpIndex":1,"What":"failed"}]}"""u8.ToArray();
        var transactions = 0;
        var handler = BucketHandler([firstEntry, secondEntry], target =>
        {
            if (
                target == $"/v1/kv/{firstKeyPath}?consistent"
                || target == $"/v1/kv/{secondKeyPath}?consistent"
            )
            {
                return Answer([], HttpStatusCode.NotFound);
            }

            if (target == TransactionRoute)
            {
                transactions++;
                return transactions == 1
                    ? Answer(refusedBody, HttpStatusCode.Conflict)
                    : Answer(AppliedBody);
            }

            return null;
        });
        var sweep = CreateScriptedSweep(handler, NullLogger<ConsulSweep>.Instance);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var sent = handler.Requests.Where(seen => seen.PathAndQuery == TransactionRoute).ToList();
        Assert.Equal(3, sent.Count);
        Assert.All(sent, seen => Assert.Equal(HttpMethod.Put, seen.Method));
        var batch = ReadOperations(sent[0].Body);
        var first = ReadOperations(sent[1].Body);
        var second = ReadOperations(sent[2].Body);
        Assert.Equal(4, batch.Length);
        Assert.Equal(2, first.Length);
        Assert.Equal(2, second.Length);
        var firstDelete = first[1].Kv;
        var secondDelete = second[1].Kv;
        Assert.NotNull(firstDelete);
        Assert.NotNull(secondDelete);
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, firstDelete.Verb);
        Assert.Equal(ConsulTxnKv.Verbs.DeleteCas, secondDelete.Verb);
        Assert.Equal(firstEntryPath, firstDelete.Key);
        Assert.Equal(secondEntryPath, secondDelete.Key);
    }

    [Fact]
    public async Task SweepAsync_32EntriesOfABucket_SendsOneTransaction()
    {
        var sent = await SweepAbsentKeysAsync(32, TestContext.Current.CancellationToken);

        var transaction = Assert.Single(sent);
        var operations = ReadOperations(transaction.Body);
        Assert.Equal(64, operations.Length);
    }

    [Fact]
    public async Task SweepAsync_33EntriesOfABucket_SendsTheLastEntryInASecondTransaction()
    {
        var sent = await SweepAbsentKeysAsync(33, TestContext.Current.CancellationToken);

        Assert.Equal(2, sent.Count);
        var first = ReadOperations(sent[0].Body);
        var second = ReadOperations(sent[1].Body);
        Assert.Equal(64, first.Length);
        Assert.Equal(2, second.Length);
    }

    [Fact]
    public async Task SweepAsync_TwoEntriesOfABucket_ReadsTheirKeysAtOnce()
    {
        const string keyspacePath = "p/prod/";
        const string firstKeyPath = "p/prod/_r/ta/";
        const string secondKeyPath = "p/prod/_r/tb/";
        const string firstRead = "/v1/kv/" + firstKeyPath + "?consistent";
        const string secondRead = "/v1/kv/" + secondKeyPath + "?consistent";
        var firstEntryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, firstKeyPath);
        var secondEntryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, secondKeyPath);
        var firstEntry = Entry(firstEntryPath, firstKeyPath, 5);
        var secondEntry = Entry(secondEntryPath, secondKeyPath, 6);
        var secondReadSent = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var handler = BucketHandler(
            [firstEntry, secondEntry],
            target =>
            {
                if (target == firstRead || target == secondRead)
                {
                    return Answer([], HttpStatusCode.NotFound);
                }

                if (target == TransactionRoute)
                {
                    return Answer(AppliedBody);
                }

                return null;
            },
            async (target, cancellationToken) =>
            {
                // The first key's read ends only once the second key's read has arrived.
                if (target == secondRead)
                {
                    secondReadSent.TrySetResult();
                }

                if (target == firstRead)
                {
                    await secondReadSent.Task.WaitAsync(WaitLimit, cancellationToken);
                }
            }
        );
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        Assert.Empty(records);
    }

    [Fact]
    public async Task SweepAsync_KeyReadFailsInAGroupOfReads_LogsSweepPassFailedAndSendsNoTransaction()
    {
        const string keyspacePath = "p/prod/";
        const string firstKeyPath = "p/prod/_r/ta/";
        const string secondKeyPath = "p/prod/_r/tb/";
        const string firstRead = "/v1/kv/" + firstKeyPath + "?consistent";
        const string secondRead = "/v1/kv/" + secondKeyPath + "?consistent";
        var firstEntryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, firstKeyPath);
        var secondEntryPath = ConsulKeys.ForExpiryEntry(keyspacePath, 10, secondKeyPath);
        var firstEntry = Entry(firstEntryPath, firstKeyPath, 5);
        var secondEntry = Entry(secondEntryPath, secondKeyPath, 6);
        var boomBody = "boom"u8.ToArray();
        var handler = BucketHandler([firstEntry, secondEntry], target =>
        {
            if (target == firstRead)
            {
                return Answer(boomBody, HttpStatusCode.InternalServerError);
            }

            if (target == secondRead)
            {
                throw new InvalidOperationException("boom");
            }

            return null;
        });
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal(EventIds.SweepPassFailed, record.Id.Id);
        Assert.IsType<CoordinationException>(record.Exception);
        Assert.Contains(handler.Requests, seen => seen.PathAndQuery == secondRead);
        Assert.DoesNotContain(handler.Requests, seen => seen.PathAndQuery == TransactionRoute);
    }

    [Fact]
    public async Task SweepAsync_PassFailsWithCoordinationException_LogsSweepPassFailedAndSweepsTheNextKeyspace()
    {
        var registryBody = RegistryBody("p/prod/", "p/test/");
        var boomBody = "boom"u8.ToArray();
        var handler = new ScriptedHandler(request =>
        {
            var target = request.RequestUri?.PathAndQuery;
            if (target == RegistryRoute)
            {
                return Answer(registryBody);
            }

            if (target == ProdBucketsRoute)
            {
                return Answer(boomBody, HttpStatusCode.InternalServerError);
            }

            if (target == TestBucketsRoute)
            {
                return Answer([], HttpStatusCode.NotFound);
            }

            throw new InvalidOperationException($"The test scripted no answer for {target}.");
        });
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Equal(EventIds.SweepPassFailed, record.Id.Id);
        Assert.IsType<CoordinationException>(record.Exception);
        Assert.Contains(handler.Requests, seen => seen.PathAndQuery == TestBucketsRoute);
    }

    [Fact]
    public async Task SweepAsync_PassFailsUnexpectedly_LogsSweepPassFaultedAndSweepsTheNextKeyspace()
    {
        var registryBody = RegistryBody("p/prod/", "p/test/");
        var handler = new ScriptedHandler(request =>
        {
            var target = request.RequestUri?.PathAndQuery;
            if (target == RegistryRoute)
            {
                return Answer(registryBody);
            }

            if (target == ProdBucketsRoute)
            {
                throw new InvalidOperationException("boom");
            }

            if (target == TestBucketsRoute)
            {
                return Answer([], HttpStatusCode.NotFound);
            }

            throw new InvalidOperationException($"The test scripted no answer for {target}.");
        });
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        await sweep.SweepAsync(TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        var record = Assert.Single(records);
        Assert.Equal(LogLevel.Error, record.Level);
        Assert.Equal(EventIds.SweepPassFaulted, record.Id.Id);
        Assert.IsType<InvalidOperationException>(record.Exception);
        Assert.Contains(handler.Requests, seen => seen.PathAndQuery == TestBucketsRoute);
    }

    [Fact]
    public async Task SweepAsync_CancelledDuringAPass_ThrowsAndLogsNothing()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var failure = new OperationCanceledException(source.Token);
        var handler = CancellingHandler(source, failure);
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sweep.SweepAsync(source.Token).AsTask()
        );

        var records = logger.Collector.GetSnapshot();
        Assert.Empty(records);
    }

    [Fact]
    public async Task SweepAsync_PassFailsAfterTheCancellation_ThrowsTheFailureAndLogsNothing()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var failure = new CoordinationException(
            CoordinationErrorCodes.Unavailable,
            outcomeUnknown: false,
            "down"
        );
        var handler = CancellingHandler(source, failure);
        var logger = new FakeLogger<ConsulSweep>();
        var sweep = CreateScriptedSweep(handler, logger);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            sweep.SweepAsync(source.Token).AsTask()
        );

        Assert.Same(failure, exception);
        var records = logger.Collector.GetSnapshot();
        Assert.Empty(records);
    }

    #endregion

    private sealed record SeenRequest(HttpMethod Method, string PathAndQuery, byte[] Body);

    private sealed class ScriptedHandler(
        Func<HttpRequestMessage, HttpResponseMessage> answer,
        Func<string, CancellationToken, ValueTask>? hold = null
    ) : HttpMessageHandler
    {
        public List<SeenRequest> Requests { get; } = [];

        private Lock Gate { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("The request has no URI.");
            byte[] body = [];
            if (request.Content is { } content)
            {
                body = await content.ReadAsByteArrayAsync(cancellationToken);
            }

            var seen = new SeenRequest(request.Method, uri.PathAndQuery, body);
            // A block, not a using declaration: the lock's scope can't be held across an await, and the hold and
            // the answer run outside the lock, so a held read keeps no other request from being recorded.
            using (Gate.EnterScope())
            {
                Requests.Add(seen);
            }

            if (hold is not null)
            {
                await hold(uri.PathAndQuery, cancellationToken);
            }

            return answer(request);
        }
    }
}
