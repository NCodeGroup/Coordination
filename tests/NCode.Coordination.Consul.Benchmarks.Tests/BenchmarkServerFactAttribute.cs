// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;

namespace NCode.Coordination.Consul.Benchmarks.Tests;

/// <summary>
/// A fact that runs only when the environment names Docker as the source of the servers, and is skipped otherwise.
/// </summary>
public sealed class BenchmarkServerFactAttribute : FactAttribute
{
    private const string ServersVariable = "NCODE_COORDINATION_CONSUL_SERVERS";

    private const string DockerValue = "docker";

    /// <summary>
    /// Initializes a new instance of the <see cref="BenchmarkServerFactAttribute"/> class.
    /// </summary>
    /// <param name="sourceFilePath">The source file of the test, filled in by the compiler.</param>
    /// <param name="sourceLineNumber">The source line of the test, filled in by the compiler.</param>
    public BenchmarkServerFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath ?? "", sourceLineNumber)
    {
        var mode = Environment.GetEnvironmentVariable(ServersVariable);
        if (mode != DockerValue)
        {
            Skip =
                $"Set {ServersVariable}={DockerValue} to run the benchmark against Consul 2.1 and 2.0 in Docker.";
        }
    }
}
