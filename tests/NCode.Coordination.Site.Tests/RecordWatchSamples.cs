// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's record watch guide and example, so it mirrors no single type.
public sealed class RecordWatchSamples
{
    private const int WatchTimeoutMilliseconds = 60_000;

    #region WatchKeyAsync Tests

    [Fact(Timeout = WatchTimeoutMilliseconds)]
    public async Task WatchKeyAsync_WhenTheRecordIsWrittenAfterTheRevision_YieldsTheNewValue()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var records = services.GetRequiredService<IRecordService>();
        var watches = services.GetRequiredService<IRecordWatchService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: RecordWatchGuide
        var keyspace = new Keyspace("shop");
        var key = keyspace.CreateKey("settings", "theme");
        var light = "light"u8.ToArray();
        var dark = "dark"u8.ToArray();
        var persistent = RecordLifetime.Persistent;
        var created = await records.CreateAsync(key, light, persistent, null, cancellationToken);

        string? theme = null;
        if (created.Revision is { } revision)
        {
            // Stands in for another node changing the theme after this node's write.
            var changed = await records.CompareAndSwapAsync(
                key,
                revision,
                dark,
                persistent,
                null,
                cancellationToken
            );
            if (!changed.IsWritten)
                throw new InvalidOperationException(
                    "Another node changed or deleted the theme first."
                );

            // Follow the changes after this node's write, so none in between is missed.
            await foreach (
                var change in watches.WatchKeyAsync(key, revision, null, cancellationToken)
            )
            {
                // After a resync, changes may be missing: read the record again.
                var record = change.IsResync
                    ? await records.ReadAsync(key, null, cancellationToken)
                    : change.Record;
                if (record is null)
                    continue;

                theme = Encoding.UTF8.GetString(record.Value.Span);
                break;
            }
        }
        // end-snippet

        var expected = Encoding.UTF8.GetString(dark);
        Assert.Equal(expected, theme);
    }

    #endregion

    #region WatchPrefixAsync Tests

    [Fact(Timeout = WatchTimeoutMilliseconds)]
    public async Task WatchPrefixAsync_WhenAFlagIsAddedAfterTheListing_YieldsIt()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var records = services.GetRequiredService<IRecordService>();
        var watches = services.GetRequiredService<IRecordWatchService>();
        var cancellationToken = TestContext.Current.CancellationToken;
        var checkout = new Keyspace("shop").CreateKey("flags", "checkout");
        var enabled = "on"u8.ToArray();
        var lifetime = RecordLifetime.Persistent;
        await records.CreateAsync(checkout, enabled, lifetime, null, cancellationToken);

        // begin-snippet: RecordWatchExample
        var keyspace = new Keyspace("shop");
        var prefix = keyspace.CreateKey("flags");
        var request = new RecordPageRequest(100);
        var flags = new Dictionary<CoordinationKey, StoredRecord>();

        // Load the feature flags. One page here; a full load reads on while a page has a ContinuationToken.
        var page = await records.ListAsync(prefix, request, null, cancellationToken);
        foreach (var record in page.Records)
            flags[record.Key] = record;

        // Stands in for another node adding a flag after the listing.
        var search = keyspace.CreateKey("flags", "search");
        var on = "on"u8.ToArray();
        await records.CreateAsync(search, on, RecordLifetime.Persistent, null, cancellationToken);

        // Watch from the listing's revision, so the flag added since is not missed.
        await foreach (
            var change in watches.WatchPrefixAsync(prefix, page.Revision, null, cancellationToken)
        )
        {
            if (change.IsResync)
            {
                // Changes may be missing: load the flags again.
                flags.Clear();
                page = await records.ListAsync(prefix, request, null, cancellationToken);
                foreach (var record in page.Records)
                    flags[record.Key] = record;
            }
            else if (change.Record is { } written)
                flags[written.Key] = written;
            else if (change.Key is { } deleted)
                flags.Remove(deleted);

            if (flags.ContainsKey(search))
                break;
        }
        // end-snippet

        var searchValue = flags[search].Value.ToArray();
        HashSet<CoordinationKey> expectedKeys = [checkout, search];
        var keys = flags.Keys.ToHashSet();
        Assert.Equal(expectedKeys, keys);
        Assert.Equal(on, searchValue);

        // A resync would have listed again and found both flags, so the watch replayed the write.
        Assert.Single(page.Records);
    }

    #endregion
}
