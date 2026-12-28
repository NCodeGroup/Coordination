// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's lease guide and example, so it mirrors no single type.
public sealed class LeaseSamples
{
    #region TryAcquireAsync Tests

    [Fact]
    public async Task TryAcquireAsync_WhenTheResourceIsFree_GrantsTheLease()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var leases = services.GetRequiredService<ILeaseService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: LeaseGuide
        var keyspace = new Keyspace("shop");
        var resource = keyspace.CreateKey("invoice-run");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var result = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
        if (result.IsAcquired)
        {
            try
            {
                // Send the fencing token with every write, so the store refuses
                // a write from a holder whose lease ran out.
                var token = result.Grant.FencingToken;
                Console.WriteLine($"Running the invoices with token {token}.");

                // Renew before the 30 seconds end, and stop the work when it returns false.
                var renewed = await leases.RenewAsync(
                    result.Grant,
                    timeToLive,
                    null,
                    cancellationToken
                );
                if (!renewed)
                    Console.WriteLine("The lease has ended, so the work stops.");
            }
            finally
            {
                // Give the lease back even when the work throws or is canceled.
                await leases.ReleaseAsync(result.Grant, null, CancellationToken.None);
            }
        }
        // end-snippet

        Assert.True(result.IsAcquired);
    }

    #endregion

    #region FencingToken Tests

    [Fact]
    public async Task FencingToken_WhenALaterHolderHasWritten_RefusesTheEarlierHoldersWrite()
    {
        var clock = new FakeTimeProvider();
        await using var services = SampleHost.Create(clock);
        var leases = services.GetRequiredService<ILeaseService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: LeaseExample
        var keyspace = new Keyspace("shop");
        var resource = keyspace.CreateKey("ledger");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);

        // The ledger keeps the greatest token it has seen and refuses a write with a lower one.
        var greatestSeen = 0L;
        bool TryWrite(FencingToken token)
        {
            if (token.Value < greatestSeen)
                return false;
            greatestSeen = token.Value;
            return true;
        }

        // Node A takes the lease, then stalls for longer than the lease lasts.
        var nodeA = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
        var stall = TimeSpan.FromSeconds(31);
        clock.Advance(stall);

        // Node B takes the lease and writes. Node A wakes up and writes too.
        var nodeB = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
        var writtenByB = nodeB.IsAcquired && TryWrite(nodeB.Grant.FencingToken);
        var writtenByA = nodeA.IsAcquired && TryWrite(nodeA.Grant.FencingToken);
        // end-snippet

        Assert.True(nodeA.IsAcquired);
        Assert.True(writtenByB);
        Assert.False(writtenByA);
    }

    #endregion
}
