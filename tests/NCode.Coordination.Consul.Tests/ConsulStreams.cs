// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// Reads the items of a watch or a subscription in a test.
/// </summary>
internal static class ConsulStreams
{
    /// <summary>
    /// Reads the next item of a stream, and fails the test when the stream ends instead.
    /// </summary>
    /// <typeparam name="T">The type of the stream's items.</typeparam>
    /// <param name="stream">The enumerator that reads the stream.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The next item.</returns>
    public static async ValueTask<T> NextAsync<T>(
        IAsyncEnumerator<T> stream,
        CancellationToken cancellationToken
    )
    {
        var moving = stream.MoveNextAsync().AsTask();
        var moved = await moving.WaitAsync(cancellationToken);

        Assert.True(moved, "The stream ended.");
        return stream.Current;
    }
}
