// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches;

/// <summary>
/// What the watches of the provider share: the store, the clock that their pauses wait on, the logger of the failures
/// they go on from and the reads that a deadline cuts short; it opens the cursor of each watch.
/// </summary>
/// <param name="store">What the services of the primitives share.</param>
/// <param name="pauses">The clock that the pauses between a watch's reads wait on.</param>
/// <param name="logger">The logger of the failures the watches go on from.</param>
/// <exception cref="ArgumentNullException">The store, the clock or the logger is null.</exception>
// ADR-1043 rules 2 and 8.
internal sealed class ConsulWatches(
    ConsulStore store,
    TimeProvider pauses,
    ILogger<ConsulWatches> logger
)
{
    /// <summary>
    /// Gets what the services of the primitives share.
    /// </summary>
    public ConsulStore Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>
    /// Gets the clock that the pauses between a watch's reads wait on.
    /// </summary>
    public TimeProvider Pauses { get; } = pauses ?? throw new ArgumentNullException(nameof(pauses));

    /// <summary>
    /// Gets the logger of the failures the watches go on from.
    /// </summary>
    public ILogger<ConsulWatches> Logger { get; } =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Gets the reads that a deadline cuts short.
    /// </summary>
    public ConsulTimedRead Reads { get; } = new(store);

    /// <summary>
    /// Opens the cursor of a watch of one key.
    /// </summary>
    /// <param name="path">The key's path.</param>
    /// <returns>The cursor, which has read nothing yet.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    public ConsulWatchCursor OpenKey(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var read = new ConsulRead();

        return new ConsulWatchCursor(this, path, read);
    }

    /// <summary>
    /// Opens the cursor of a watch of every key that starts with a prefix.
    /// </summary>
    /// <param name="prefix">The prefix.</param>
    /// <returns>The cursor, which has read nothing yet.</returns>
    /// <exception cref="ArgumentNullException">The prefix is null.</exception>
    public ConsulWatchCursor OpenPrefix(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        var read = new ConsulRead { Recurse = true };

        return new ConsulWatchCursor(this, prefix, read);
    }
}
