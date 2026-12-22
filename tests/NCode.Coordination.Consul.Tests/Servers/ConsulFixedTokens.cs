// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// Supplies the same tokens on every draw, so a test knows the owner token of each grant that it makes.
/// </summary>
/// <param name="owner">The owner token of every grant.</param>
internal sealed class ConsulFixedTokens(OwnerToken owner) : IConsulTokens
{
    /// <summary>
    /// The token of every probe's key.
    /// </summary>
    public const string ProbeToken = "0123456789abcdef";

    /// <inheritdoc />
    public string NextProbeToken() => ProbeToken;

    /// <inheritdoc />
    public OwnerToken NextOwnerToken() => owner;
}
