// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Draws the random delays that writers wait before they try again, so tests can substitute them.
/// </summary>
internal interface IEtcdJitter
{
    /// <summary>
    /// Draws a delay of whole milliseconds from 0 to a ceiling.
    /// </summary>
    /// <param name="ceiling">The longest delay, inclusive.</param>
    /// <returns>A delay from 0 to <paramref name="ceiling"/>.</returns>
    TimeSpan Next(TimeSpan ceiling);
}
