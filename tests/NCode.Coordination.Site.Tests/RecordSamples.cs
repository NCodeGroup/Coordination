// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's record guide and example, so it mirrors no single type.
public sealed class RecordSamples
{
    #region CompareAndSwapAsync Tests

    [Fact]
    public async Task CompareAndSwapAsync_WhenTheRevisionStillMatches_WritesTheNewValue()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var records = services.GetRequiredService<IRecordService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: RecordGuide
        var keyspace = new Keyspace("shop");
        var key = keyspace.CreateKey("settings", "theme");
        var light = "light"u8.ToArray();
        var dark = "dark"u8.ToArray();
        var persistent = RecordLifetime.Persistent;

        // The key is new here, so this first write can't conflict.
        await records.CreateAsync(key, light, persistent, null, cancellationToken);

        // Read the record, then write it only if nobody has changed it since.
        var isWritten = false;
        var stored = await records.ReadAsync(key, null, cancellationToken);
        if (stored is not null)
        {
            var result = await records.CompareAndSwapAsync(
                key,
                stored.Revision,
                dark,
                persistent,
                null,
                cancellationToken
            );

            // Conflict means another node wrote first: read again and decide again.
            isWritten = result.IsWritten;
        }
        // end-snippet

        Assert.True(isWritten);
        var current = await records.ReadAsync(key, null, cancellationToken);
        Assert.NotNull(current);
        var value = current.Value.ToArray();
        Assert.Equal(dark, value);
    }

    #endregion

    #region TakeAsync Tests

    [Fact]
    public async Task TakeAsync_WhenTheCodeIsRedeemedTwice_GivesItOnlyToTheFirst()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var records = services.GetRequiredService<IRecordService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: RecordExample
        // Issue a password reset code that works once, for ten minutes.
        var keyspace = new Keyspace("shop");
        var resetCode = Guid.NewGuid();
        var key = keyspace.CreateKey("password-reset", resetCode);
        var tenMinutes = TimeSpan.FromMinutes(10);
        var timeToLive = new TimeToLive(tenMinutes);
        var lifetime = RecordLifetime.ForTimeToLive(timeToLive);
        var userId = "user-42"u8.ToArray();
        await records.CreateAsync(key, userId, lifetime, null, cancellationToken);

        // The user clicks the link twice. The read and the delete are one step, so one click wins.
        var firstClick = await records.TakeAsync(key, null, cancellationToken);
        var secondClick = await records.TakeAsync(key, null, cancellationToken);
        if (firstClick is not null)
        {
            var user = Encoding.UTF8.GetString(firstClick.Value.Span);
            Console.WriteLine($"Resetting the password of {user}.");
        }
        // end-snippet

        Assert.NotNull(firstClick);
        var redeemedBy = firstClick.Value.ToArray();
        Assert.Equal(userId, redeemedBy);
        Assert.Null(secondClick);
    }

    #endregion
}
