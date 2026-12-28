// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's semaphore guide and example, so it mirrors no single type.
public sealed class SemaphoreSamples
{
    private const int WaitTimeoutMilliseconds = 60_000;

    #region TryAcquireAsync Tests

    [Fact]
    public async Task TryAcquireAsync_WhenASlotIsFree_GrantsASlot()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var semaphores = services.GetRequiredService<ISemaphoreService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SemaphoreGuide
        const int capacity = 3;
        var keyspace = new Keyspace("shop");
        var encoder = keyspace.CreateKey("video-encoder");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var result = await semaphores.TryAcquireAsync(
            encoder,
            capacity,
            terms,
            null,
            cancellationToken
        );
        if (result.IsAcquired)
        {
            var grant = result.Grant;
            try
            {
                // At most three holders run at once. Send the slot's fencing token
                // with every write, so a store refuses a holder whose slot ran out.
                var token = grant.FencingToken;
                Console.WriteLine($"Encoding in slot {grant.Slot} with token {token}.");
            }
            finally
            {
                // Free the slot even when the work throws or is canceled.
                await semaphores.ReleaseAsync(grant, null, CancellationToken.None);
            }
        }
        // end-snippet

        Assert.True(result.IsAcquired);
    }

    #endregion

    #region WaitForReleaseAsync Tests

    [Fact(Timeout = WaitTimeoutMilliseconds)]
    public async Task WaitForReleaseAsync_WhenAHolderReleases_LetsTheWaiterTryAgain()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var semaphores = services.GetRequiredService<ISemaphoreService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SemaphoreExample
        // The partner's API takes two calls at a time, across the whole cluster.
        const int capacity = 2;
        var keyspace = new Keyspace("shop");
        var api = keyspace.CreateKey("partner-api");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var first = await semaphores.TryAcquireAsync(api, capacity, terms, null, cancellationToken);
        var second = await semaphores.TryAcquireAsync(
            api,
            capacity,
            terms,
            null,
            cancellationToken
        );
        var third = await semaphores.TryAcquireAsync(api, capacity, terms, null, cancellationToken);

        // The third caller is told Full. It waits for a slot to free, then tries again,
        // since the wait holds no slot for it.
        var wait = semaphores.WaitForReleaseAsync(api, null, cancellationToken);
        if (first.IsAcquired)
            await semaphores.ReleaseAsync(first.Grant, null, cancellationToken);
        await wait;
        var retry = await semaphores.TryAcquireAsync(api, capacity, terms, null, cancellationToken);
        // end-snippet

        Assert.True(first.IsAcquired);
        Assert.True(second.IsAcquired);
        Assert.Equal(SemaphoreAcquireStatus.Full, third.Status);
        Assert.True(retry.IsAcquired);
    }

    #endregion
}
