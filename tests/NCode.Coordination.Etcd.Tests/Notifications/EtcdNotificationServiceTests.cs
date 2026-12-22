// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Notifications.Tests;

public sealed class EtcdNotificationServiceTests(EtcdServers servers) : IDisposable
{
    private const string Created =
        "{\"result\":{\"header\":{\"revision\":\"10\"},\"created\":true}}";

    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    private static CoordinationKey Topic { get; } = Keyspace.CreateKey("topic");

    private static string Range(long version, long revision) =>
        $$$"""{"header":{"revision":"{{{revision}}}"},"kvs":[{"key":"YQ==","value":"eyJ2IjoxLCJkYXRhIjoiIn0=","mod_revision":"{{{revision}}}","version":"{{{version}}}"}],"count":"1"}""";

    private static string Put(long version, long revision, string payload)
    {
        var state = new EtcdState
        {
            Version = EtcdStates.CurrentVersion,
            Data = Encoding.UTF8.GetBytes(payload),
        };
        var value = EtcdStates.Serialize(state);
        var encoded = Convert.ToBase64String(value);

        return $$$"""{"result":{"header":{"revision":"{{{revision}}}"},"events":[{"kv":{"key":"YQ==","value":"{{{encoded}}}","mod_revision":"{{{revision}}}","version":"{{{version}}}"}}]}}""";
    }

    private static async ValueTask<List<string>> TakeAsync(
        IAsyncEnumerable<Notification> notifications,
        int count,
        CancellationToken cancellationToken
    )
    {
        var taken = new List<string>(count);
        await using var stream = notifications.GetAsyncEnumerator(cancellationToken);
        while (taken.Count < count && await stream.MoveNextAsync())
        {
            var notification = stream.Current;
            var payload = Encoding.UTF8.GetString(notification.Payload.Span);
            var text = notification.IsResync
                ? $"resync {notification.Sequence}"
                : $"{notification.Sequence} {payload}";
            taken.Add(text);
        }

        return taken;
    }

    private EtcdServiceSetup<EtcdNotificationService> Setup { get; } =
        new(servers, (server, _, keys) =>
        {
            var watches = EtcdTestScope.CreateWatches(server);
            return new EtcdNotificationService(server, keys, watches);
        });

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    public void Dispose()
    {
        Scope.Dispose();
        Setup.Dispose();
    }

    private EtcdNotificationService CreateScripted()
    {
        var server = EtcdScriptedServers.Create(Scope, Handler);
        var keys = EtcdTestScope.CreateKeys();
        var watches = EtcdTestScope.CreateWatches(server);

        return new EtcdNotificationService(server, keys, watches);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullServer_Throws()
    {
        var keys = EtcdTestScope.CreateKeys();
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdNotificationService(null!, keys, watches)
        );

        Assert.Equal("server", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKeys_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var watches = EtcdTestScope.CreateWatches(server);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdNotificationService(server, null!, watches)
        );

        Assert.Equal("keys", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullWatches_Throws()
    {
        var server = EtcdScriptedServers.Create(Scope);
        var keys = EtcdTestScope.CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new EtcdNotificationService(server, keys, null!)
        );

        Assert.Equal("watches", exception.ParamName);
    }

    #endregion

    #region PublishAsync Tests

    [Fact]
    public async Task PublishAsync_NullTopic_Throws()
    {
        var service = CreateScripted();

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await service.PublishAsync(
                null!,
                (byte[])[1],
                null,
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal("topic", exception.ParamName);
    }

    [Fact]
    public async Task PublishAsync_APayloadOverTheLimit_ThrowsAndSendsNothing()
    {
        var service = CreateScripted();
        var payload = new byte[CoordinationLimits.MaxPayloadLength + 1];

        var exception = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.PublishAsync(Topic, payload, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("payload", exception.ParamName);
        Assert.StartsWith(
            EtcdNotificationService.PayloadTooLongMessage,
            exception.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(Handler.Uris);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PublishAsync_TwoMessages_NumbersThemByTheTopicKeysVersion(string release)
    {
        var (server, service) = Setup.Create(release);
        var cancellationToken = TestContext.Current.CancellationToken;
        var topic = Setup.Keyspace.CreateKey("topic");
        var name = Setup.Keys.ForKey(topic, EtcdKeys.Topics);

        await service.PublishAsync(topic, (byte[])[1], null, cancellationToken);
        await service.PublishAsync(topic, (byte[])[2], null, cancellationToken);

        var read = new EtcdRangeRequest { Key = name };
        var response = await server.RangeAsync(read, cancellationToken);
        var held = Assert.Single(response.Kvs);
        var state = EtcdStates.Read(held.Value);
        var payload = EtcdStates.ReadPayload(state);
        Assert.Equal(2L, held.Version);
        Assert.Equal(0L, held.Lease);
        Assert.Equal([2], payload);
    }

    #endregion

    #region SubscribeAsync Tests

    [Fact]
    public void SubscribeAsync_NullTopic_Throws()
    {
        var service = CreateScripted();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            service.SubscribeAsync(null!, null, TestContext.Current.CancellationToken)
        );

        Assert.Equal("topic", exception.ParamName);
    }

    [Fact]
    public async Task SubscribeAsync_AVersionThatSkipsOne_ResyncsBeforeItsMessage()
    {
        var service = CreateScripted();
        var four = Put(4, 11, "d");
        var older = Put(1, 12, "x");
        var six = Put(6, 13, "f");
        var range = Range(3, 10);
        Handler.Answer(HttpStatusCode.OK, range);
        Handler.AnswerLines(
            Created,
            four,
            "{\"result\":{\"header\":{\"revision\":\"12\"},\"events\":[{\"type\":\"DELETE\",\"kv\":{\"key\":\"YQ==\",\"mod_revision\":\"12\"}}]}}",
            older,
            six
        );
        var notifications = service.SubscribeAsync(
            Topic,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(notifications, 4, TestContext.Current.CancellationToken);

        Assert.Equal(["resync 0", "4 d", "resync 4", "6 f"], taken);
        var watch = Handler.Bodies.ElementAt(1);
        Assert.Contains("\"start_revision\":\"11\"", watch, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SubscribeAsync_ACompactedRevision_ReadsTheTopicAgainAndResyncs()
    {
        var service = CreateScripted();
        var eight = Put(8, 21, "h");
        var first = Range(3, 10);
        var second = Range(7, 20);
        Handler.Answer(HttpStatusCode.OK, first);
        Handler.AnswerLines(
            Created,
            "{\"result\":{\"header\":{},\"canceled\":true,\"compact_revision\":\"15\"}}"
        );
        Handler.Answer(HttpStatusCode.OK, second);
        Handler.AnswerLines(Created, eight);
        var notifications = service.SubscribeAsync(
            Topic,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(notifications, 3, TestContext.Current.CancellationToken);

        Assert.Equal(["resync 0", "resync 0", "8 h"], taken);
        var resumed = Handler.Bodies.ElementAt(3);
        Assert.Contains("\"start_revision\":\"21\"", resumed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SubscribeAsync_ATopicNeverPublished_StartsBeforeItsFirstMessage()
    {
        var service = CreateScripted();
        var one = Put(1, 6, "a");
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"5\"}}");
        Handler.AnswerLines(Created, one);
        var notifications = service.SubscribeAsync(
            Topic,
            null,
            TestContext.Current.CancellationToken
        );

        var taken = await TakeAsync(notifications, 2, TestContext.Current.CancellationToken);

        Assert.Equal(["resync 0", "1 a"], taken);
    }

    #endregion
}
