// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A theory that runs only when <see cref="EtcdServers.Enabled"/> is true, and is skipped otherwise.
/// </summary>
public sealed class EtcdServerTheoryAttribute : TheoryAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EtcdServerTheoryAttribute"/> class.
    /// </summary>
    /// <param name="sourceFilePath">The source file of the test, filled in by the compiler.</param>
    /// <param name="sourceLineNumber">The source line of the test, filled in by the compiler.</param>
    public EtcdServerTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath ?? "", sourceLineNumber)
    {
        if (!EtcdServers.Enabled)
        {
            Skip =
                $"Set {EtcdServers.EnvironmentVariable}=docker to run the tests against etcd in Docker.";
        }
    }
}
