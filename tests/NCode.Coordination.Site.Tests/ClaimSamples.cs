// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's claim guide and example, so it mirrors no single type.
public sealed class ClaimSamples
{
    #region TryClaimAsync Tests

    [Fact]
    public async Task TryClaimAsync_WhenNoNodeHasTheWindow_ClaimsIt()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var claims = services.GetRequiredService<IClaimService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: ClaimGuide
        var keyspace = new Keyspace("shop");
        var name = keyspace.CreateKey("hourly-report");
        var hour = TimeSpan.FromHours(1);
        var now = TimeProvider.System.GetUtcNow();
        var window = TimeWindow.Containing(now, hour);

        // Keep the claim past the window's end, with two minutes for clock differences.
        var allowance = TimeSpan.FromMinutes(2);
        if (window.TryCreateTimeToLive(now, allowance, out var timeToLive))
        {
            var status = await claims.TryClaimAsync(
                name,
                window,
                timeToLive,
                null,
                cancellationToken
            );
            if (status == ClaimStatus.Claimed)
                Console.WriteLine($"Running the report for the hour from {window.Start}.");
        }
        // end-snippet

        Assert.NotNull(timeToLive);
        var again = await claims.TryClaimAsync(name, window, timeToLive, null, cancellationToken);
        Assert.Equal(ClaimStatus.Taken, again);
    }

    [Fact]
    public async Task TryClaimAsync_WhenThreeNodesTryTheSameWindow_ClaimsItOnce()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var claims = services.GetRequiredService<IClaimService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: ClaimExample
        var keyspace = new Keyspace("shop");
        var name = keyspace.CreateKey("daily-digest");
        var oneDay = TimeSpan.FromDays(1);
        var twoDays = TimeSpan.FromDays(2);
        var now = TimeProvider.System.GetUtcNow();
        var today = TimeWindow.Containing(now, oneDay);
        var timeToLive = new TimeToLive(twoDays);

        // Every node's timer fires; the first to claim today sends the digest.
        string[] nodes = ["node-a", "node-b", "node-c"];
        var sent = new List<string>();
        foreach (var node in nodes)
        {
            var status = await claims.TryClaimAsync(
                name,
                today,
                timeToLive,
                null,
                cancellationToken
            );
            if (status == ClaimStatus.Claimed)
                sent.Add(node);
        }
        // end-snippet

        Assert.Equal(["node-a"], sent);
    }

    #endregion
}
