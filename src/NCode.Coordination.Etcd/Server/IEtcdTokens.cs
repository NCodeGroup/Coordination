// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Supplies the random tokens that name the keys the etcd provider writes for itself, such as the startup probe's, so
/// tests can substitute them.
/// </summary>
internal interface IEtcdTokens
{
    /// <summary>
    /// Draws the token that names one probe's key.
    /// </summary>
    /// <returns>16 lowercase hexadecimal digits.</returns>
    string NextProbeToken();
}
