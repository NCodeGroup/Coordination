// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// A turn to write: the session that locks the turn's key.
/// </summary>
/// <param name="path">The path of the turn's key.</param>
/// <param name="session">The id of the session that locks the key.</param>
/// <param name="turns">The turns that took it.</param>
// ADR-1064 rule 2.
internal sealed class ConsulTurn(string path, string session, ConsulTurns turns)
{
    /// <summary>
    /// Gets the check that holds while the turn's session still locks its key.
    /// </summary>
    public ConsulTxnKv Check { get; } = ConsulOperations.CheckSession(path, session);

    /// <summary>
    /// Gives the turn up by destroying its session.
    /// </summary>
    /// <returns>A task that completes when the session is destroyed.</returns>
    public ValueTask GiveUpAsync() => turns.DestroyAsync(session);
}
