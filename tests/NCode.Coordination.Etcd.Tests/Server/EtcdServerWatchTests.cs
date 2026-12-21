// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerWatchTests : IDisposable
{
    private static Uri First { get; } = new("http://127.0.0.1:2379/");

    private static Uri Second { get; } = new("http://127.0.0.2:2379/");

    private EtcdQueuedHandler Handler { get; } = new();

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdServer CreateServer(params Uri[] endpoints)
    {
        var client = new HttpClient(Handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var settings = new EtcdSettings([.. endpoints], EtcdTestScope.KeyPrefix);
        var server = new EtcdServer(transport, settings, null);
        Scope.Own(server);
        Scope.Own(transport);
        Scope.Own(client);
        return server;
    }

    #region RangeAtAsync Tests

    [Fact]
    public async Task RangeAtAsync_AnEndpoint_SendsTheReadThere()
    {
        var server = CreateServer(First, Second);
        Handler.Answer(HttpStatusCode.OK, "{\"header\":{\"revision\":\"9\"},\"count\":\"2\"}");
        var request = new EtcdRangeRequest { Key = "k/"u8.ToArray(), CountOnly = true };

        var response = await server.RangeAtAsync(1, request, TestContext.Current.CancellationToken);

        Assert.Equal(2L, response.Count);
        var uri = Assert.Single(Handler.Uris);
        Assert.Equal("http://127.0.0.2:2379/v3/kv/range", uri?.AbsoluteUri);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public async Task RangeAtAsync_NoSuchEndpoint_Throws(int endpoint)
    {
        var server = CreateServer(First, Second);
        var request = new EtcdRangeRequest { Key = "k/"u8.ToArray() };

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await server.RangeAtAsync(endpoint, request, TestContext.Current.CancellationToken)
        );

        Assert.Equal("endpoint", exception.ParamName);
    }

    [Fact]
    public async Task RangeAtAsync_NullRequest_Throws()
    {
        var server = CreateServer(First);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await server.RangeAtAsync(0, null!, TestContext.Current.CancellationToken)
        );

        Assert.Equal("request", exception.ParamName);
    }

    #endregion
}
