// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using System.Text.Json;

namespace NCode.Coordination.Etcd.Tests.Servers;

public sealed class EtcdServersTests(EtcdServers servers)
{
    private static async ValueTask<(HttpStatusCode Status, JsonElement Body)> PostAsync(
        HttpClient client,
        Uri endpoint,
        string path,
        string json,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var requestUri = new Uri(endpoint, path);
        using var response = await client.PostAsync(requestUri, content, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var body = await JsonSerializer.DeserializeAsync<JsonElement>(
            stream,
            cancellationToken: cancellationToken
        );

        return (response.StatusCode, body);
    }

    #region Single Tests

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Single_StatusWithoutToken_Returns400(string release)
    {
        using var client = new HttpClient();
        var single = servers.Single(release);
        var endpoint = Assert.Single(single.Endpoints);

        var (status, _) = await PostAsync(
            client,
            endpoint,
            "v3/maintenance/status",
            "{}",
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [EtcdServerTheory]
    [InlineData(EtcdImages.Release37)]
    [InlineData(EtcdImages.Release35)]
    public async Task Single_AuthenticateWithUser_ReturnsToken(string release)
    {
        using var client = new HttpClient();
        var single = servers.Single(release);
        var endpoint = Assert.Single(single.Endpoints);
        var json =
            $$"""{"name":"{{EtcdCluster.UserName}}","password":"{{EtcdCluster.Password}}"}""";

        var (status, body) = await PostAsync(
            client,
            endpoint,
            "v3/auth/authenticate",
            json,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.OK, status);
        var token = body.GetProperty("token").GetString();
        var isTokenEmpty = string.IsNullOrEmpty(token);
        Assert.False(isTokenEmpty);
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
        List<string?> versions = [];

        foreach (var endpoint in endpoints)
        {
            var (status, body) = await PostAsync(
                client,
                endpoint,
                "v3/maintenance/status",
                "{}",
                TestContext.Current.CancellationToken
            );

            Assert.Equal(HttpStatusCode.OK, status);
            var version = body.GetProperty("version").GetString();
            versions.Add(version);
        }

        Assert.Equal<string?>([release, release, release], versions);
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

        Assert.Equal(HttpStatusCode.OK, status);
        var members = body.GetProperty("members").EnumerateArray();
        var names = members.Select(x => x.GetProperty("name").GetString());
        var sorted = names.Order(StringComparer.Ordinal);
        Assert.Equal<string?>(["m0", "m1", "m2"], sorted);
    }

    #endregion
}
