// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;
using System.Security.Cryptography;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Draws tokens from <see cref="RandomNumberGenerator"/>.
/// </summary>
internal sealed class ConsulRandomTokens : IConsulTokens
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
    public OwnerToken NextOwnerToken()
    {
        Span<byte> bytes = stackalloc byte[OwnerTokenBytes];
        RandomNumberGenerator.Fill(bytes);
        var text = Base64Url.EncodeToString(bytes);

        return new OwnerToken(text);
    }
}
