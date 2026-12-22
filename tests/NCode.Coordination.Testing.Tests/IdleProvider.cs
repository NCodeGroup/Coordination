// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Testing.Tests;

/// <summary>
/// A provider that declares no primitive and serves nothing.
/// </summary>
internal sealed class IdleProvider : ICoordinationProvider
{
    /// <inheritdoc />
    public ProviderDeclaration Declaration { get; } = new("idle", []);

    /// <inheritdoc />
    public object? GetPrimitiveService(Type serviceType) => null;

    /// <inheritdoc />
    public ValueTask ProbeAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
