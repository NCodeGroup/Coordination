// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Supplies the random tokens that name the keys the etcd provider writes for itself, such as the startup probe's, and
/// the owner tokens of its grants, so tests can substitute them.
/// </summary>
internal interface IEtcdTokens
{
    /// <summary>
    /// Draws the token that names one probe's key.
    /// </summary>
    /// <returns>16 lowercase hexadecimal digits.</returns>
    string NextProbeToken();

    /// <summary>
    /// Draws the owner token of a grant, which renewing and releasing the grant require.
    /// </summary>
    /// <returns>22 characters of base64url without padding, which carry 128 random bits.</returns>
    string NextOwnerToken();
}
