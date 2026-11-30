// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// A server a run measures a provider against, started or connected to.
/// </summary>
/// <param name="configure">Registers the provider against this server and binds it.</param>
/// <param name="resource">
/// What the run disposes once it ends, or <see langword="null"/> for a server that already runs.
/// </param>
public sealed class BenchmarkServer(
    Action<ICoordinationBuilder> configure,
    IAsyncDisposable? resource
)
{
    /// <summary>
    /// Gets the action that registers the provider against this server and binds it.
    /// </summary>
    public Action<ICoordinationBuilder> Configure { get; } = configure;

    /// <summary>
    /// Gets what the run disposes once it ends, such as the server's container, or <see langword="null"/> for a
    /// server that already runs.
    /// </summary>
    public IAsyncDisposable? Resource { get; } = resource;
}
