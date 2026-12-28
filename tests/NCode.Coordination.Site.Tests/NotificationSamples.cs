// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's notification guide and example, so it mirrors no single type.
public sealed class NotificationSamples
{
    private const int SubscribeTimeoutMilliseconds = 60_000;

    #region SubscribeAsync Tests

    [Fact(Timeout = SubscribeTimeoutMilliseconds)]
    public async Task SubscribeAsync_WhenAMessageIsPublished_YieldsAResyncThenTheMessage()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var notifications = services.GetRequiredService<INotificationService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: NotificationGuide
        var keyspace = new Keyspace("shop");
        var topic = keyspace.CreateKey("prices-changed");
        var lamp = "lamp"u8.ToArray();
        var reloads = 0;
        string? changed = null;
        await foreach (
            var notification in notifications.SubscribeAsync(topic, null, cancellationToken)
        )
        {
            if (notification.IsResync)
            {
                // The stream has started, or messages were missed: reload what the topic covers.
                reloads++;

                // Stands in for another node announcing that the lamp's price changed.
                await notifications.PublishAsync(topic, lamp, null, cancellationToken);
                continue;
            }

            changed = Encoding.UTF8.GetString(notification.Payload.Span);
            break;
        }
        // end-snippet

        var expected = Encoding.UTF8.GetString(lamp);
        Assert.Equal(1, reloads);
        Assert.Equal(expected, changed);
    }

    [Fact(Timeout = SubscribeTimeoutMilliseconds)]
    public async Task SubscribeAsync_WhenAPriceChanges_DropsOnlyThatPriceFromTheCache()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var notifications = services.GetRequiredService<INotificationService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: NotificationExample
        var keyspace = new Keyspace("shop");
        var topic = keyspace.CreateKey("prices-changed");
        var lamp = "lamp"u8.ToArray();
        var cache = new Dictionary<string, decimal>();
        await foreach (
            var notification in notifications.SubscribeAsync(topic, null, cancellationToken)
        )
        {
            if (notification.IsResync)
            {
                // Something may have been missed, so trust nothing in the cache.
                cache.Clear();
                cache["lamp"] = 20m;
                cache["chair"] = 45m;

                // Stands in for another node changing the lamp's price.
                await notifications.PublishAsync(topic, lamp, null, cancellationToken);
                continue;
            }

            // The payload names the product; its new price is read when it's next needed.
            var product = Encoding.UTF8.GetString(notification.Payload.Span);
            cache.Remove(product);
            break;
        }
        // end-snippet

        var dropped = Encoding.UTF8.GetString(lamp);
        Assert.DoesNotContain(dropped, cache.Keys);
        Assert.Single(cache);
    }

    #endregion
}
