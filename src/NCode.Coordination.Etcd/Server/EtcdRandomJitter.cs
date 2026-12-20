// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Draws delays from <see cref="RandomNumberGenerator"/>.
/// </summary>
internal sealed class EtcdRandomJitter : IEtcdJitter
{
    /// <inheritdoc />
    public TimeSpan Next(TimeSpan ceiling) =>
        TimeSpan.FromMilliseconds(
            RandomNumberGenerator.GetInt32((int)ceiling.TotalMilliseconds + 1)
        );
}
