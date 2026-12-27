// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's session guide and example, so it mirrors no single type.
public sealed class SessionSamples
{
    #region KeepAliveAsync Tests

    [Fact]
    public async Task KeepAliveAsync_WhenTheSessionIsOpen_RenewsIt()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sessions = services.GetRequiredService<ISessionService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SessionGuide
        var keyspace = new Keyspace("shop");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var session = await sessions.OpenAsync(keyspace, timeToLive, null, cancellationToken);

        // Repeat about every third of the time to live. When IsRenewed is false,
        // the session and everything tied to it have ended: stop the work.
        var keepAlive = await sessions.KeepAliveAsync(session.Id, null, cancellationToken);

        // At shutdown, close the session: everything tied to it ends at once.
        await sessions.CloseAsync(session.Id, null, cancellationToken);
        // end-snippet

        Assert.True(keepAlive.IsRenewed);
    }

    #endregion

    #region CloseAsync Tests

    [Fact]
    public async Task CloseAsync_WhenALeaseIsTiedToTheSession_FreesTheLease()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sessions = services.GetRequiredService<ISessionService>();
        var leases = services.GetRequiredService<ILeaseService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SessionExample
        var keyspace = new Keyspace("shop");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var session = await sessions.OpenAsync(keyspace, timeToLive, null, cancellationToken);

        // The node takes the label printer's lease on its session.
        var printer = keyspace.CreateKey("printer", 7);
        var terms = LeaseTerms.ForSession(session.Id);
        var first = await leases.TryAcquireAsync(printer, terms, null, cancellationToken);

        // The node shuts down: one call gives back everything it held.
        await sessions.CloseAsync(session.Id, null, cancellationToken);

        // Another node takes the printer at once, without waiting for an expiry.
        var nextTerms = LeaseTerms.ForTimeToLive(timeToLive);
        var next = await leases.TryAcquireAsync(printer, nextTerms, null, cancellationToken);
        // end-snippet

        Assert.True(first.IsAcquired);
        Assert.True(next.IsAcquired);
    }

    #endregion
}
