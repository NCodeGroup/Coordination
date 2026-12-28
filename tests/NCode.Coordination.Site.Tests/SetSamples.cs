// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's set guide and example, so it mirrors no single type.
public sealed class SetSamples
{
    private static readonly DateTimeOffset Now = new(2025, 1, 1, 9, 0, 0, TimeSpan.Zero);

    #region ListAsync Tests

    [Fact]
    public async Task ListAsync_WhenAMemberWasRemoved_ReturnsOnlyTheOthers()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sets = services.GetRequiredService<ISetService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SetGuide
        var keyspace = new Keyspace("shop");
        var key = keyspace.CreateKey("signed-in", "alice");
        var eightHours = TimeSpan.FromHours(8);
        var timeToLive = new TimeToLive(eightHours);
        KeySegment laptop = "laptop";
        KeySegment phone = "phone";
        await sets.AddAsync(key, laptop, timeToLive, null, cancellationToken);
        await sets.AddAsync(key, phone, timeToLive, null, cancellationToken);

        // Alice signs out on her laptop.
        await sets.RemoveAsync(key, laptop, null, cancellationToken);

        var devices = await sets.ListAsync(key, null, cancellationToken);
        foreach (var device in devices)
            Console.WriteLine($"Alice is signed in on her {device}.");
        // end-snippet

        Assert.Equal([phone], devices);
    }

    [Fact]
    public async Task ListAsync_WhenAViewerStopsAddingItself_DropsItAfterItsTimeToLive()
    {
        var clock = new FakeTimeProvider(Now);
        await using var services = SampleHost.Create(clock);
        var sets = services.GetRequiredService<ISetService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SetExample
        // Who is viewing a document: each viewer's browser adds it again every 20 seconds.
        var keyspace = new Keyspace("shop");
        var viewers = keyspace.CreateKey("document-viewers", 42);
        var oneMinute = TimeSpan.FromSeconds(60);
        var timeToLive = new TimeToLive(oneMinute);
        KeySegment alice = "alice";
        KeySegment bob = "bob";
        await sets.AddAsync(viewers, alice, timeToLive, null, cancellationToken);
        await sets.AddAsync(viewers, bob, timeToLive, null, cancellationToken);

        // Bob closes his laptop, and Alice's browser adds her again.
        var fortySeconds = TimeSpan.FromSeconds(40);
        clock.Advance(fortySeconds);
        await sets.AddAsync(viewers, alice, timeToLive, null, cancellationToken);
        clock.Advance(fortySeconds);

        var present = await sets.ListAsync(viewers, null, cancellationToken);
        // end-snippet

        Assert.Equal([alice], present);
    }

    #endregion
}
