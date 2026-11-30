// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Benchmarks;

/// <summary>
/// A server a provider's benchmark can run against, and the flag that names a running one.
/// </summary>
/// <param name="name">The name of the server, which is also its endpoint flag without the leading dashes.</param>
/// <param name="endpointValue">The name of the endpoint flag's value in the help, such as <c>host:port</c>.</param>
/// <param name="endpointHelp">The help text of the endpoint flag.</param>
/// <param name="startAsync">
/// Starts the server, or connects to the running one at the address given, which is <see langword="null"/> when none
/// is.
/// </param>
public sealed class BenchmarkServerDefinition(
    string name,
    string endpointValue,
    string endpointHelp,
    Func<string?, CancellationToken, ValueTask<BenchmarkServer>> startAsync
)
{
    /// <summary>
    /// Gets the name of the server, which is also its endpoint flag without the leading dashes.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Gets the name of the endpoint flag's value in the help, such as <c>host:port</c>.
    /// </summary>
    public string EndpointValue { get; } = endpointValue;

    /// <summary>
    /// Gets the help text of the endpoint flag.
    /// </summary>
    public string EndpointHelp { get; } = endpointHelp;

    /// <summary>
    /// Gets the function that starts the server, or connects to the running one at the address given, which is
    /// <see langword="null"/> when none is.
    /// </summary>
    public Func<string?, CancellationToken, ValueTask<BenchmarkServer>> StartAsync { get; } =
        startAsync;
}
