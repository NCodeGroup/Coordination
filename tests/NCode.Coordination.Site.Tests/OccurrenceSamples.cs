// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's occurrence guide and example, so it mirrors no single type.
public sealed class OccurrenceSamples
{
    #region TryRecordAsync Tests

    [Fact]
    public async Task TryRecordAsync_WhenTheMessageIsNew_ReportsRecorded()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var occurrences = services.GetRequiredService<IOccurrenceService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: OccurrenceGuide
        var keyspace = new Keyspace("shop");
        var messageId = Guid.NewGuid();
        var key = keyspace.CreateKey("webhook", messageId);
        var oneDay = TimeSpan.FromDays(1);
        var timeToLive = new TimeToLive(oneDay);
        var status = await occurrences.TryRecordAsync(key, timeToLive, null, cancellationToken);
        if (status == OccurrenceStatus.Recorded)
            Console.WriteLine($"Processing message {messageId} for the first time.");
        // end-snippet

        Assert.Equal(OccurrenceStatus.Recorded, status);
    }

    [Fact]
    public async Task TryRecordAsync_WhenTheMessageWasRecorded_ReportsDuplicate()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var occurrences = services.GetRequiredService<IOccurrenceService>();
        var cancellationToken = TestContext.Current.CancellationToken;
        var messageId = Guid.NewGuid();
        var key = new Keyspace("shop").CreateKey("webhook", messageId);
        var oneDay = TimeSpan.FromDays(1);
        var timeToLive = new TimeToLive(oneDay);
        await occurrences.TryRecordAsync(key, timeToLive, null, cancellationToken);

        var status = await occurrences.TryRecordAsync(key, timeToLive, null, cancellationToken);

        Assert.Equal(OccurrenceStatus.Duplicate, status);
    }

    [Fact]
    public async Task TryRecordAsync_WhenAPaymentIsDeliveredTwice_ChargesItOnce()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var occurrences = services.GetRequiredService<IOccurrenceService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: OccurrenceExample
        var keyspace = new Keyspace("shop");
        var oneDay = TimeSpan.FromDays(1);
        var timeToLive = new TimeToLive(oneDay);

        // The payment provider delivers payment-1 twice.
        string[] deliveries = ["payment-1", "payment-2", "payment-1"];
        var charged = new List<string>();
        foreach (var paymentId in deliveries)
        {
            var key = keyspace.CreateKey("payment-webhook", paymentId);
            var status = await occurrences.TryRecordAsync(key, timeToLive, null, cancellationToken);
            if (status == OccurrenceStatus.Duplicate)
                continue;

            charged.Add(paymentId);
        }
        // end-snippet

        string[] expected = [deliveries[0], deliveries[1]];
        Assert.Equal(expected, charged);
    }

    #endregion
}
