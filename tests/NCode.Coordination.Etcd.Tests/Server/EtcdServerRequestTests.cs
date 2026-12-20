// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Net;
using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Tests.Servers;
using NCode.Coordination.Etcd.Wire;
using static NCode.Coordination.Etcd.Tests.Servers.EtcdTestScope;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdServerRequestTests(EtcdServers servers) : IDisposable
{
    private static Uri ClosedEndpoint { get; } = new("http://127.0.0.1:1/");

    private EtcdTestScope Scope { get; } = new();

    public void Dispose() => Scope.Dispose();

    private EtcdServer CreateServer(
        ImmutableArray<Uri> endpoints,
        EtcdCredentials? credentials,
        int maxRequestBytes = EtcdSettings.DefaultMaxRequestBytes
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix) { MaxRequestBytes = maxRequestBytes };
        var transport = EtcdTransport.Create();
        var server = new EtcdServer(transport, settings, credentials);
        Scope.Own(server);
        Scope.Own(transport);

        return server;
    }

    private EtcdServer CreateServer(
        ImmutableArray<Uri> endpoints,
        EtcdCredentials? credentials,
        HttpMessageHandler handler
    )
    {
        var settings = new EtcdSettings(endpoints, KeyPrefix);
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var transport = EtcdTransport.FromHostClient(client);
        var server = new EtcdServer(transport, settings, credentials);
        Scope.Own(server);
        Scope.Own(transport);
        Scope.Own(client);

        return server;
    }

    #region PutAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_NewKey_CreatesItAtTheRevisionItAnswers(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, User);
        var key = NewKey("test");
        var put = new EtcdPutRequest { Key = key, Value = [1, 2] };
        var range = new EtcdRangeRequest { Key = key };

        var response = await server.PutAsync(put, TestContext.Current.CancellationToken);

        var stored = await server.RangeAsync(range, TestContext.Current.CancellationToken);
        Assert.NotNull(response.Header);
        var created = Assert.Single(stored.Kvs);
        Assert.Equal(response.Header.Revision, created.CreateRevision);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_OutsideThePermittedPrefix_IsAccessDeniedAndKnown(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, User);
        var put = new EtcdPutRequest { Key = "outside/"u8.ToArray(), Value = [1] };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_WithALeaseThatDoesNotExist_ThrowsLeaseNotFound(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, User);
        var put = new EtcdPutRequest
        {
            Key = NewKey("test"),
            Value = [1],
            Lease = 0x7FFF_0000_0000_0001,
        };

        await Assert.ThrowsAsync<EtcdLeaseNotFoundException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_WithAStaleToken_RenewsItAndWorks(string release)
    {
        var single = servers.Single(release);
        var inner = EtcdTransport.CreateHandler();
        var stale = new StaleTokenHandler(inner);
        var server = CreateServer(single.Endpoints, User, stale);
        var put = new EtcdPutRequest { Key = NewKey("test"), Value = [1] };

        var response = await server.PutAsync(put, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, stale.StaleStatus);
        Assert.NotNull(response.Header);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_WithoutAUserOnAnAuthenticatedServer_IsLimitExceededAndKnown(
        string release
    )
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, null);
        var put = new EtcdPutRequest { Key = NewKey("test"), Value = [1] };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task PutAsync_AfterARefusedEndpoint_FailsOnceAndThenWorks(string release)
    {
        ImmutableArray<Uri> endpoints = [ClosedEndpoint, .. servers.Cluster(release).Endpoints];
        var inner = EtcdTransport.CreateHandler();
        var refusing = new RefusingHandler(inner, ClosedEndpoint);
        var server = CreateServer(endpoints, null, refusing);
        var put = new EtcdPutRequest { Key = NewKey("test"), Value = [1] };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.PutAsync(put, TestContext.Current.CancellationToken).AsTask()
        );
        var response = await server.PutAsync(put, TestContext.Current.CancellationToken);

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.NotNull(response.Header);
    }

    #endregion

    #region RangeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task RangeAsync_RangeOfAKey_ReturnsItsValue(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, User);
        var key = NewKey("test");
        var rangeEnd = EtcdKeys.RangeEnd(key);
        byte[] value = [1, 2];
        var put = new EtcdPutRequest { Key = key, Value = value };
        var range = new EtcdRangeRequest { Key = key, RangeEnd = rangeEnd };
        await server.PutAsync(put, TestContext.Current.CancellationToken);

        var response = await server.RangeAsync(range, TestContext.Current.CancellationToken);

        var stored = Assert.Single(response.Kvs);
        Assert.Equal(value, stored.Value);
    }

    #endregion

    #region DeleteRangeAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task DeleteRangeAsync_WithPrevKv_DeletesTheKeyAndReturnsItsValue(string release)
    {
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, User);
        var key = NewKey("test");
        byte[] value = [1, 2];
        var put = new EtcdPutRequest { Key = key, Value = value };
        var delete = new EtcdDeleteRangeRequest { Key = key, PrevKv = true };
        await server.PutAsync(put, TestContext.Current.CancellationToken);

        var response = await server.DeleteRangeAsync(delete, TestContext.Current.CancellationToken);

        Assert.Equal(1, response.Deleted);
        var previous = Assert.Single(response.PrevKvs);
        Assert.Equal(value, previous.Value);
    }

    #endregion

    #region AuthenticateAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task AuthenticateAsync_WithAWrongPassword_IsAccessDenied(string release)
    {
        const string password = "wrong-password";
        var credentials = new EtcdCredentials(EtcdCluster.UserName, password);
        var single = servers.Single(release);
        var server = CreateServer(single.Endpoints, credentials);

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.AuthenticateAsync(TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.AccessDenied, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.StartsWith(EtcdServer.AuthenticationRefusedPrefix, exception.Message);
        Assert.DoesNotContain(password, exception.Message);
    }

    #endregion

    #region TxnAsync Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TxnAsync_ComparingCreateRevision_SucceedsOnceAndThenFails(string release)
    {
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Endpoints, null);
        var key = NewKey("test");
        var compare = new EtcdCompare
        {
            Result = EtcdCompare.Results.Equal,
            Target = EtcdCompare.Targets.Create,
            Key = key,
            CreateRevision = 0,
        };
        var put = new EtcdRequestOp
        {
            RequestPut = new EtcdPutRequest { Key = key, Value = [1] },
        };
        var read = new EtcdRequestOp { RequestRange = new EtcdRangeRequest { Key = key } };
        var txn = new EtcdTxnRequest
        {
            Compare = [compare],
            Success = [put],
            Failure = [read],
        };

        var first = await server.TxnAsync(txn, TestContext.Current.CancellationToken);
        var second = await server.TxnAsync(txn, TestContext.Current.CancellationToken);

        Assert.True(first.Succeeded);
        Assert.NotNull(first.Header);
        Assert.False(second.Succeeded);
        var response = Assert.Single(second.Responses);
        Assert.NotNull(response.ResponseRange);
        var stored = Assert.Single(response.ResponseRange.Kvs);
        Assert.Equal(first.Header.Revision, stored.CreateRevision);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TxnAsync_With129Ranges_IsLimitExceededAndKnown(string release)
    {
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Endpoints, null);
        var read = new EtcdRequestOp
        {
            RequestRange = new EtcdRangeRequest { Key = NewKey("test") },
        };
        EtcdRequestOp[] reads = [.. Enumerable.Repeat(read, 129)];
        var txn = new EtcdTxnRequest { Success = reads };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TxnAsync(txn, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.LimitExceeded, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TxnAsync_With128Ranges_AnswersEachRange(string release)
    {
        const int count = 128;
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Endpoints, null);
        var keys = new byte[count][];
        var writes = new EtcdRequestOp[count];
        var reads = new EtcdRequestOp[count];
        for (var index = 0; index < count; index++)
        {
            var key = NewKey("test");
            byte[] value = [(byte)index];
            var put = new EtcdPutRequest { Key = key, Value = value };
            var range = new EtcdRangeRequest { Key = key };
            keys[index] = key;
            writes[index] = new EtcdRequestOp { RequestPut = put };
            reads[index] = new EtcdRequestOp { RequestRange = range };
        }
        var write = new EtcdTxnRequest { Success = writes };
        var txn = new EtcdTxnRequest { Success = reads };
        await server.TxnAsync(write, TestContext.Current.CancellationToken);

        var response = await server.TxnAsync(txn, TestContext.Current.CancellationToken);

        Assert.True(response.Succeeded);
        Assert.Equal(count, response.Responses.Length);
        for (var index = 0; index < count; index++)
        {
            var answer = response.Responses[index].ResponseRange;
            Assert.NotNull(answer);
            var stored = Assert.Single(answer.Kvs);
            byte[] expected = [(byte)index];
            Assert.Equal(keys[index], stored.Key);
            Assert.Equal(expected, stored.Value);
        }
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task TxnAsync_OfFourMebibytes_IsUnavailableAndKnown(string release)
    {
        const int maxRequestBytes = 10 << 20;
        var cluster = servers.Cluster(release);
        var server = CreateServer(cluster.Endpoints, null, maxRequestBytes);
        var id = Guid.NewGuid().ToString("N");
        var prefix = $"{KeyPrefix}test/{id}/";
        var value = new byte[65_536];
        var writes = new EtcdRequestOp[64];
        for (var index = 0; index < writes.Length; index++)
        {
            var key = Encoding.UTF8.GetBytes($"{prefix}{index}");
            var put = new EtcdPutRequest { Key = key, Value = value };
            writes[index] = new EtcdRequestOp { RequestPut = put };
        }
        var txn = new EtcdTxnRequest { Success = writes };

        var exception = await Assert.ThrowsAsync<CoordinationException>(() =>
            server.TxnAsync(txn, TestContext.Current.CancellationToken).AsTask()
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    #endregion

    /// <summary>
    /// Sends the first request that carries a token with a token etcd never issued in its place, and records etcd's
    /// answer to it.
    /// </summary>
    private sealed class StaleTokenHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private const string AuthorizationHeader = "Authorization";

        public HttpStatusCode? StaleStatus { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (StaleStatus is not null || !request.Headers.Contains(AuthorizationHeader))
            {
                return await base.SendAsync(request, cancellationToken);
            }

            request.Headers.Remove(AuthorizationHeader);
            request.Headers.TryAddWithoutValidation(AuthorizationHeader, "stale.1");
            var response = await base.SendAsync(request, cancellationToken);
            StaleStatus = response.StatusCode;
            return response;
        }
    }

    /// <summary>
    /// Refuses each request to one endpoint, as a closed port does, and sends every other request on.
    /// </summary>
    private sealed class RefusingHandler(HttpMessageHandler inner, Uri refused)
        : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.RequestUri?.Authority != refused.Authority)
            {
                return base.SendAsync(request, cancellationToken);
            }

            var error = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
            return Task.FromException<HttpResponseMessage>(error);
        }
    }
}
