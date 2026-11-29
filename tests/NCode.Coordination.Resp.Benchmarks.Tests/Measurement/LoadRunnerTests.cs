// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Tests.Measurement;

public sealed class LoadRunnerTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    private static LoadSettings CreateSettings(int concurrency, TimeSpan warmup) =>
        new(concurrency, warmup, Window);

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_Operations_CountsOnlyTheMeasuredWindow()
    {
        var calls = 0L;

        var result = await LoadRunner.RunAsync(
            CreateSettings(concurrency: 2, warmup: TimeSpan.FromMilliseconds(50)),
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
            CreateSettings(concurrency: 2, warmup: TimeSpan.Zero),
            async (_, _, _) =>
            {
                await Task.Yield();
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
                CreateSettings(concurrency: 2, warmup: TimeSpan.Zero),
                async (_, _, _) =>
                {
                    await Task.Yield();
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
            CreateSettings(concurrency: 3, warmup: TimeSpan.Zero),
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
