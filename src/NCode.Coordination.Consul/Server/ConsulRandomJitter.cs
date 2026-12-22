// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Draws delays from <see cref="RandomNumberGenerator"/>.
/// </summary>
internal sealed class ConsulRandomJitter : IConsulJitter
{
    /// <inheritdoc />
    public TimeSpan Next(TimeSpan ceiling)
    {
        var milliseconds = RandomNumberGenerator.GetInt32((int)ceiling.TotalMilliseconds + 1);

        return TimeSpan.FromMilliseconds(milliseconds);
    }
}
