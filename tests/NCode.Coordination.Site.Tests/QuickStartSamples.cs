// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NCode.Coordination.Site.Tests;

// Holds the samples that the documentation site's quick start shows, so it mirrors no single type.
public sealed class QuickStartSamples
{
    #region TryAcquireAsync Tests

    [Fact]
    public async Task TryAcquireAsync_WhenTheHostHasStarted_GrantsTheLease()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        string[] args = [];

        // begin-snippet: QuickStart
        var builder = Host.CreateApplicationBuilder(args);
        var binding = new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName);
        builder.Services.AddCoordination(coordination =>
            coordination.AddInProcessProvider().Bind(binding)
        );

        using var host = builder.Build();
        await host.StartAsync(cancellationToken);

        var leases = host.Services.GetRequiredService<ILeaseService>();
        var resource = new Keyspace("shop").CreateKey("invoice-run");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);
        var result = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
        if (result.IsAcquired)
        {
            // Only the holder runs the invoices, and sends result.Grant.FencingToken
            // with each write, so a store can refuse a holder whose lease ran out.
            Console.WriteLine($"Running the invoices with token {result.Grant.FencingToken}.");
            await leases.ReleaseAsync(result.Grant, null, cancellationToken);
        }

        await host.StopAsync(cancellationToken);
        // end-snippet

        Assert.True(result.IsAcquired);
    }

    #endregion
}
