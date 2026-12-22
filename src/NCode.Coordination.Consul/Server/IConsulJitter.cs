// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Draws the random delay before a provider's first sweep, so that the instances of a deployment don't sweep in step,
/// and so tests can substitute it.
/// </summary>
// ADR-1041 rule 7.
internal interface IConsulJitter
{
    /// <summary>
    /// Draws a delay of whole milliseconds from 0 to a ceiling.
    /// </summary>
    /// <param name="ceiling">The longest delay, inclusive.</param>
    /// <returns>A delay from 0 to <paramref name="ceiling"/>.</returns>
    TimeSpan Next(TimeSpan ceiling);
}
