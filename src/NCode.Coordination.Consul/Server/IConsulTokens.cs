// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// Supplies the random tokens of the Consul provider, the token that names a startup probe's key and the owner token
/// of a grant, so tests can substitute them.
/// </summary>
internal interface IConsulTokens
{
    /// <summary>
    /// Draws the token that names one probe's key.
    /// </summary>
    /// <returns>16 lowercase hexadecimal digits.</returns>
    string NextProbeToken();

    /// <summary>
    /// Draws the owner token of a new grant, such as a lease's.
    /// </summary>
    /// <returns>128 random bits in unpadded base64url: 22 characters.</returns>
    OwnerToken NextOwnerToken();
}
