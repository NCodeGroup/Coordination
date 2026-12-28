// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's counter guide and example, so it mirrors no single type.
public sealed class CounterSamples
{
    private static readonly DateTimeOffset Now = new(2025, 1, 1, 9, 20, 0, TimeSpan.Zero);

    #region IncrementAsync Tests

    [Fact]
    public async Task IncrementAsync_WhenCalledTwiceInOneHour_ReturnsTwo()
    {
        var timeProvider = new FakeTimeProvider(Now);
        await using var services = SampleHost.Create(timeProvider);
        var counters = services.GetRequiredService<ICounterService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: CounterGuide
        var keyspace = new Keyspace("shop");
        var hour = TimeSpan.FromHours(1);
        var now = timeProvider.GetUtcNow();
        var thisHour = TimeWindow.Containing(now, hour);

        // The window's start in the key gives each hour a counter of its own.
        var key = keyspace.CreateKey("failed-sign-ins", "alice", thisHour.Segment);

        // The counter ends with its hour, plus a minute for clock differences.
        var allowance = TimeSpan.FromMinutes(1);
        long failures = 0;
        if (thisHour.TryCreateTimeToLive(now, allowance, out var timeToLive))
        {
            await counters.IncrementAsync(key, 1, timeToLive, null, cancellationToken);
            failures = await counters.IncrementAsync(key, 1, timeToLive, null, cancellationToken);
        }

        if (failures >= 5)
            Console.WriteLine("Alice can't sign in again until the next hour.");
        // end-snippet

        Assert.Equal(2, failures);
    }

    #endregion

    #region IncrementBatchAsync Tests

    [Fact]
    public async Task IncrementBatchAsync_WhenTheUsersLimitIsPassed_LeavesTheCompanyCounterAlone()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var counters = services.GetRequiredService<ICounterService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: CounterExample
        // An export of 60 rows counts against Alice's quota of 100 and her company's of 1,000.
        const long rows = 60;
        var keyspace = new Keyspace("shop");
        var user = keyspace.CreateKey("rows-exported", "user", "alice");
        var company = keyspace.CreateKey("rows-exported", "company", "contoso");
        var oneHour = TimeSpan.FromHours(1);
        var timeToLive = new TimeToLive(oneHour);
        CounterIncrement[] export =
        [
            new(user, rows, limit: 100, timeToLive),
            new(company, rows, limit: 1_000, timeToLive),
        ];
        var first = await counters.IncrementBatchAsync(export, null, cancellationToken);

        // The second export takes Alice to 120 of 100: the batch stops there, so the company isn't charged.
        var second = await counters.IncrementBatchAsync(export, null, cancellationToken);
        if (second.ExceededIndex == 0)
            Console.WriteLine("Alice's export is refused: her quota is used up.");
        // end-snippet

        var userRows = await counters.ReadAsync(user, null, cancellationToken);
        var companyRows = await counters.ReadAsync(company, null, cancellationToken);
        Assert.Null(first.ExceededIndex);
        Assert.Equal(0, second.ExceededIndex);
        Assert.Equal(2 * rows, userRows);
        Assert.Equal(rows, companyRows);
    }

    #endregion
}
