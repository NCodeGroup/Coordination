// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;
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

    /// <summary>
    /// The number of random bytes of an owner token: 128 bits.
    /// </summary>
    private const int OwnerTokenBytes = 16;

    /// <inheritdoc />
    public string NextProbeToken() =>
        RandomNumberGenerator.GetHexString(ProbeTokenDigits, lowercase: true);

    /// <inheritdoc />
    public string NextOwnerToken()
    {
        Span<byte> bytes = stackalloc byte[OwnerTokenBytes];
        RandomNumberGenerator.Fill(bytes);

        return Base64Url.EncodeToString(bytes);
    }
}
