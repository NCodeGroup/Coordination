// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.IO.Pipelines;
using System.Net;
using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordWatchServiceTests : IDisposable
{
    private const string Created =
        "{\"result\":{\"header\":{\"revision\":\"10\"},\"created\":true}}";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static EtcdKeys Keys { get; } = EtcdTestScope.CreateKeys();

    private static CoordinationKey Prefix { get; } = Keyspace.CreateKey("cfg");

    private static CoordinationKey Key { get; } = Keyspace.CreateKey("cfg", "a");

    private static string Name(CoordinationKey key)
    {
        var name = Keys.ForKey(key, EtcdKeys.Records);
        return Convert.ToBase64String(name);
    }

    private static string Written(CoordinationKey key, long revision, byte value)
    {
        var name = Name(key);
        byte[] bytes = [value];
        var envelope = EtcdRecordEnvelope.Write(key, bytes);
        var encoded = Convert.ToBase64String(envelope);

        return $$$"""{"result":{"header":{"revision":"{{{revision}}}"},"events":[{"kv":{"key":"{{{name}}}","value":"{{{encoded}}}","mod_revision":"{{{revision}}}"}}]}}""";
    }

    private static string Deleted(CoordinationKey key, long revision)
    {
        var name = Name(key);

        return $$$"""{"type":"DELETE","kv":{"key":"{{{name}}}","mod_revision":"{{{revision}}}"}}""";
    }

    private static async ValueTask WriteLinesAsync(
        PipeWriter body,
        CancellationToken cancellationToken,
        params string[] lines
    )
    {
        foreach (var line in lines)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            await body.WriteAsync(bytes, cancellationToken);
        }
    }

    private static async ValueTask<List<string>> TakeAsync(
        IAsyncEnumerable<RecordChange> changes,
        int count,
        CancellationToken cancellationToken
    )
    {
        var taken = new List<string>(count);
        await using var stream = changes.GetAsyncEnumerator(cancellationToken);
        while (taken.Count < count && await stream.MoveNextAsync())
        {
            var change = stream.Current;
            var revision = change.Revision.Value;
            var text = change.Kind switch
            {
                RecordChangeKind.Written => $"written {change.Key} {revision}",
                RecordChangeKind.Deleted => $"deleted {change.Key} {revision}",
                _ => $"resync {revision}",
            };
            taken.Add(text);
        }

        return taken;
    }

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdRecordWatchService CreateService()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var watches = EtcdTestScope.CreateWatches(server);

        return new EtcdRecordWatchService(Keys, watches);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdRecordWatchService(null!, watches)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdRecordWatchService(Keys, null!)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    #endregion

    #region WatchKeyAsync Tests

    [Fact]
    public void WatchKeyAsync_NullKey_Throws()
    {
        var service = CreateService();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchKeyAsync(null!, null, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public async Task WatchKeyAsync_AfterARevision_StreamsTheChangesAfterIt()
    {
        var service = CreateService();
        var written = Written(Key, 8, 1);
        var deleted = Deleted(Key, 9);
        var body = Handler.AnswerWritable();
        await WriteLinesAsync(
            body,
            TestContext.Current.CancellationToken,
            Created,
            written,
            "{\"result\":{\"header\":{\"revision\":\"9\"},\"events\":[" + deleted + "]}}"
        );
        var after = new Revision(7);
        var changes = service.WatchKeyAsync(
            Key,
            after,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(changes, 2, TestContext.Current.CancellationToken);

        Assert.Equal([$"written {Key} 8", $"deleted {Key} 9"], taken);
        var watch = Assert.Single(Handler.Bodies);
        Assert.Contains("\"start_revision\":\"8\"", watch, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WatchKeyAsync_ACompactedRevision_ReadsTheRevisionAndResyncs()
    {
        var service = CreateService();
        var written = Written(Key, 21, 1);
        Handler.AnswerLines(
            Created,
            "{\"result\":{\"header\":{},\"canceled\":true,\"compact_revision\":\"15\"}}"
        );
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"20\"}}");
        Handler.AnswerLines(Created, written);
        var after = new Revision(7);
        var changes = service.WatchKeyAsync(
            Key,
            after,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(changes, 2, TestContext.Current.CancellationToken);

        Assert.Equal(["resync 20", $"written {Key} 21"], taken);
        var read = Handler.Bodies.ElementAt(1);
        Assert.Contains("\"count_only\":true", read, StringComparison.Ordinal);
        var resumed = Handler.Bodies.ElementAt(2);
        Assert.Contains("\"start_revision\":\"21\"", resumed, StringComparison.Ordinal);
    }

    #endregion

    #region WatchPrefixAsync Tests

    [Fact]
    public void WatchPrefixAsync_NullPrefix_Throws()
    {
        var service = CreateService();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.WatchPrefixAsync(null!, null, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("prefix", exception.ParamName);
    }

    [Fact]
    public async Task WatchPrefixAsync_DeletionsWithoutTheirPreviousValues_ResyncOnceAtTheirRevision()
    {
        var service = CreateService();
        var other = Keyspace.CreateKey("cfg", "b");
        var deletedA = Deleted(Key, 11);
        var deletedB = Deleted(other, 11);
        var written = Written(other, 12, 2);
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"10\"}}");
        Handler.AnswerLines(
            Created,
            "{\"result\":{\"header\":{\"revision\":\"11\"},\"events\":["
                + deletedA
                + ","
                + deletedB
                + "]}}",
            written
        );
        var changes = service.WatchPrefixAsync(
            Prefix,
            null,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(changes, 3, TestContext.Current.CancellationToken);

        Assert.Equal(["resync 10", "resync 11", $"written {other} 12"], taken);
    }

    [Fact]
    public async Task WatchPrefixAsync_ADeletionWithItsPreviousValue_NamesTheKeyItHeld()
    {
        var service = CreateService();
        var name = Name(Key);
        byte[] bytes = [1];
        var envelope = EtcdRecordEnvelope.Write(Key, bytes);
        var encoded = Convert.ToBase64String(envelope);
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"10\"}}");
        Handler.AnswerLines(
            Created,
            $$$"""{"result":{"header":{"revision":"11"},"events":[{"type":"DELETE","kv":{"key":"{{{name}}}","mod_revision":"11"},"prev_kv":{"key":"{{{name}}}","value":"{{{encoded}}}","mod_revision":"9"}}]}}"""
        );
        var changes = service.WatchPrefixAsync(
            Prefix,
            null,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(changes, 2, TestContext.Current.CancellationToken);

        Assert.Equal(["resync 10", $"deleted {Key} 11"], taken);
    }

    #endregion
}
