// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// Draws no delay, so a test's repeated attempts follow each other at once.
/// </summary>
internal sealed class ConsulZeroJitter : IConsulJitter
{
    /// <inheritdoc />
    public TimeSpan Next(TimeSpan ceiling) => TimeSpan.Zero;
}
