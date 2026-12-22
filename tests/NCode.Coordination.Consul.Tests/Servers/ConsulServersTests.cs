// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using System.Text.Json;

namespace NCode.Coordination.Consul.Tests.Servers;

public sealed class ConsulServersTests(ConsulServers servers)
{
    private static async ValueTask<HttpStatusCode> PutAsync(
        HttpClient client,
        Uri address,
        string key,
        string? token,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent("value", Encoding.UTF8, "text/plain");
        var requestUri = new Uri(address, $"v1/kv/{key}");
        using var request = new HttpRequestMessage(HttpMethod.Put, requestUri);
        request.Content = content;
        if (token is not null)
        {
            request.Headers.Add("X-Consul-Token", token);
        }

        using var response = await client.SendAsync(request, cancellationToken);

        return response.StatusCode;
    }

    #region Single Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Single_PutWithoutToken_Returns403(string release)
    {
        using var client = new HttpClient();
        var address = servers.Single(release).Address;
        var key = ConsulTestScope.NewKey("servers");

        var status = await PutAsync(
            client,
            address,
            key,
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Single_PutWithToken_Returns200(string release)
    {
        using var client = new HttpClient();
        var address = servers.Single(release).Address;
        var key = ConsulTestScope.NewKey("servers");

        var status = await PutAsync(
            client,
            address,
            key,
            ConsulCluster.Token,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, status);
    }

    #endregion

    #region Cluster Tests

    [ConsulServerTheory]
    [InlineData(ConsulImages.Release21)]
    [InlineData(ConsulImages.Release20)]
    public async Task Cluster_Peers_ListsThreePeers(string release)
    {
        using var client = new HttpClient();
        var addresses = servers.Cluster(release).Addresses;

        // The seam's own test reads the peers from one node; this one asks each node, so every node sees all three.
        foreach (var address in addresses)
        {
            var requestUri = new Uri(address, "v1/status/peers");
            using var response = await client.GetAsync(
                requestUri,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(
                TestContext.Current.CancellationToken
            );
            var peers = await JsonSerializer.DeserializeAsync<JsonElement>(
                stream,
                cancellationToken: TestContext.Current.CancellationToken
            );

            var count = peers.GetArrayLength();
            Assert.Equal(3, count);
        }
    }

    #endregion
}
