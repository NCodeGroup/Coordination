// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A fact that runs only when <see cref="EtcdServers.Enabled"/> is true, and is skipped otherwise.
/// </summary>
public sealed class EtcdServerFactAttribute : FactAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EtcdServerFactAttribute"/> class.
    /// </summary>
    /// <param name="sourceFilePath">The source file of the test, filled in by the compiler.</param>
    /// <param name="sourceLineNumber">The source line of the test, filled in by the compiler.</param>
    public EtcdServerFactAttribute(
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
