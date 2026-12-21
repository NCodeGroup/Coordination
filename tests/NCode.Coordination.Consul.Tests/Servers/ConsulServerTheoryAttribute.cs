// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A theory that runs only when <see cref="ConsulServers.Enabled"/> is true, and is skipped otherwise.
/// </summary>
public sealed class ConsulServerTheoryAttribute : TheoryAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConsulServerTheoryAttribute"/> class.
    /// </summary>
    /// <param name="sourceFilePath">The source file of the test, filled in by the compiler.</param>
    /// <param name="sourceLineNumber">The source line of the test, filled in by the compiler.</param>
    public ConsulServerTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath ?? "", sourceLineNumber)
    {
        if (!ConsulServers.Enabled)
        {
            Skip =
                $"Set {ConsulServers.EnvironmentVariable}=docker to run the tests against Consul in Docker.";
        }
    }
}
