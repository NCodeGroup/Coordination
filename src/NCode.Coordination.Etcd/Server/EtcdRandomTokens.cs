// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Draws tokens from <see cref="RandomNumberGenerator"/>.
/// </summary>
internal sealed class EtcdRandomTokens : IEtcdTokens
{
    /// <summary>
    /// The number of hexadecimal digits of a probe's token.
    /// </summary>
    private const int ProbeTokenDigits = 16;

    /// <inheritdoc />
    public string NextProbeToken() =>
        RandomNumberGenerator.GetHexString(ProbeTokenDigits, lowercase: true);
}
