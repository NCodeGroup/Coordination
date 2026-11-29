// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Tests.Measurement;

public class LoadRunnerTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(200);

    private static LoadSettings CreateSettings(int concurrency) =>
        new(concurrency, TimeSpan.FromMilliseconds(50), Window);

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_Operations_CountsOnlyTheMeasuredWindow()
    {
        var calls = 0L;

        var result = await LoadRunner.RunAsync(
            CreateSettings(concurrency: 2),
            async (_, _, cancellationToken) =>
            {
                Interlocked.Increment(ref calls);
                await Task.Delay(1, cancellationToken);
            },
            TestContext.Current.CancellationToken
        );

        Assert.True(result.Operations > 0);
        Assert.True(result.Operations < Interlocked.Read(ref calls));
        Assert.Equal(0, result.Errors);
        Assert.Equal(Window, result.Elapsed);
        Assert.True(result.Latency.P50 > TimeSpan.Zero);
    }

    [Fact]
    public async Task RunAsync_CoordinationFailure_CountsAnError()
    {
        var result = await LoadRunner.RunAsync(
            CreateSettings(concurrency: 2),
            async (_, _, cancellationToken) =>
            {
                await Task.Delay(1, cancellationToken);
                throw new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    true,
                    "The server is unavailable."
                );
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, result.Operations);
        Assert.True(result.Errors > 0);
    }

    [Fact]
    public async Task RunAsync_OtherException_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await LoadRunner.RunAsync(
                CreateSettings(concurrency: 2),
                async (_, _, cancellationToken) =>
                {
                    await Task.Delay(1, cancellationToken);
                    throw new InvalidOperationException("The operation is broken.");
                },
                TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task RunAsync_Workers_GetTheirIndex()
    {
        var seen = new ConcurrentDictionary<int, byte>();

        await LoadRunner.RunAsync(
            CreateSettings(concurrency: 3),
            async (worker, _, cancellationToken) =>
            {
                seen[worker] = 0;
                await Task.Delay(1, cancellationToken);
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal([0, 1, 2], seen.Keys.Order().ToArray());
    }

    #endregion
}
