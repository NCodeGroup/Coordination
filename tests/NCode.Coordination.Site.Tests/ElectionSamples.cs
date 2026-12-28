// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's election guide and example, so it mirrors no single type.
public sealed class ElectionSamples
{
    #region TryLeadAsync Tests

    [Fact]
    public async Task TryLeadAsync_WhenTheRoleIsFree_ElectsTheNode()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var elections = services.GetRequiredService<IElectionService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: ElectionGuide
        var keyspace = new Keyspace("shop");
        var role = keyspace.CreateKey("scheduler");
        var address = "http://10.0.0.4:8080"u8.ToArray();
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var result = await elections.TryLeadAsync(role, address, terms, null, cancellationToken);
        if (result.IsElected)
        {
            var leadership = result.Leadership;
            try
            {
                // Lead: send the term as the fencing token with every write.
                Console.WriteLine($"Leading in term {leadership.Leader.Term}.");

                // Renew before the 30 seconds end, and stop leading when it returns false.
                var renewed = await elections.RenewAsync(
                    leadership,
                    timeToLive,
                    null,
                    cancellationToken
                );
                if (!renewed)
                    Console.WriteLine("The leadership has ended, so the node stops leading.");
            }
            finally
            {
                // Step down even when the work throws or is canceled.
                await elections.ResignAsync(leadership, null, CancellationToken.None);
            }
        }
        // end-snippet

        Assert.True(result.IsElected);
    }

    #endregion

    #region ReadAsync Tests

    [Fact]
    public async Task ReadAsync_WhenANodeLeads_ReturnsTheAddressItPublished()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var elections = services.GetRequiredService<IElectionService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: ElectionExample
        var keyspace = new Keyspace("shop");
        var role = keyspace.CreateKey("scheduler");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var addressA = "http://10.0.0.4:8080"u8.ToArray();
        var addressB = "http://10.0.0.5:8080"u8.ToArray();
        var nodeA = await elections.TryLeadAsync(role, addressA, terms, null, cancellationToken);
        var nodeB = await elections.TryLeadAsync(role, addressB, terms, null, cancellationToken);

        // Node B isn't elected, so it reads who is and sends the work there.
        var view = await elections.ReadAsync(role, null, cancellationToken);
        var leaderAddress = view.Leader is { } leader
            ? Encoding.UTF8.GetString(leader.Value.Span)
            : null;
        // end-snippet

        var expected = Encoding.UTF8.GetString(addressA);
        Assert.True(nodeA.IsElected);
        Assert.Equal(ElectionStatus.Led, nodeB.Status);
        Assert.Equal(expected, leaderAddress);
    }

    #endregion
}
