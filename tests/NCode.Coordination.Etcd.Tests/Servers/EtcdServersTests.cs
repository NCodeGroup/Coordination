// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json;

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdServersTests(EtcdServers servers)
{
    private static async ValueTask<(int Status, JsonElement Body)> PostAsync(
        HttpClient client,
        Uri endpoint,
        string path,
        string json,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(
            new Uri(endpoint, path),
            content,
            cancellationToken
        );
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var body = await JsonSerializer.DeserializeAsync<JsonElement>(
            stream,
            cancellationToken: cancellationToken
        );

        return ((int)response.StatusCode, body);
    }

    #region Single Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Single_StatusWithoutToken_Returns400(string release)
    {
        using var client = new HttpClient();
        var endpoint = Assert.Single(servers.Single(release).Endpoints);

        var (status, body) = await PostAsync(
            client,
            endpoint,
            "v3/maintenance/status",
            "{}",
            TestContext.Current.CancellationToken
        );

        Assert.Equal(400, status);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Single_AuthenticateWithUser_ReturnsToken(string release)
    {
        using var client = new HttpClient();
        var endpoint = Assert.Single(servers.Single(release).Endpoints);
        var json =
            $$"""{"name":"{{EtcdCluster.UserName}}","password":"{{EtcdCluster.Password}}"}""";

        var (status, body) = await PostAsync(
            client,
            endpoint,
            "v3/auth/authenticate",
            json,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(200, status);
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
    }

    #endregion

    #region Cluster Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Cluster_Status_ReportsTheRelease(string release)
    {
        using var client = new HttpClient();
        var endpoints = servers.Cluster(release).Endpoints;
        Assert.Equal(3, endpoints.Length);

        foreach (var endpoint in endpoints)
        {
            var (status, body) = await PostAsync(
                client,
                endpoint,
                "v3/maintenance/status",
                "{}",
                TestContext.Current.CancellationToken
            );

            Assert.Equal(200, status);
            Assert.Equal(release, body.GetProperty("version").GetString());
        }
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Cluster_MemberList_ListsThreeMembers(string release)
    {
        using var client = new HttpClient();
        var endpoint = servers.Cluster(release).Endpoints[0];

        var (status, body) = await PostAsync(
            client,
            endpoint,
            "v3/cluster/member/list",
            "{}",
            TestContext.Current.CancellationToken
        );

        Assert.Equal(200, status);
        Assert.Equal(3, body.GetProperty("members").GetArrayLength());
    }

    #endregion
}
