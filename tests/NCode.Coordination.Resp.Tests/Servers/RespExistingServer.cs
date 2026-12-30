// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Tests.Servers;

/// <summary>
/// Names a Valkey server that the tests don't start, such as a managed cache, which the existing-server conformance
/// suites run against only when its configuration string is set.
/// </summary>
internal static class RespExistingServer
{
    /// <summary>
    /// The environment variable that holds the StackExchange.Redis configuration string of the existing server.
    /// </summary>
    public const string EnvironmentVariable = "NCODE_COORDINATION_RESP_EXISTING_SERVER";

    /// <summary>
    /// The reason an existing-server test skips while the variable is unset. It never holds the configuration string,
    /// which can carry a password.
    /// </summary>
    public const string SkipReason =
        "Set "
        + EnvironmentVariable
        + " to a StackExchange.Redis configuration string to run the suites against an existing Valkey server.";

    /// <summary>
    /// Gets the configuration string of the existing server, or null when the variable is unset, empty or white space.
    /// </summary>
    public static string? Configuration
    {
        get
        {
            var value = Environment.GetEnvironmentVariable(EnvironmentVariable);
            return Read(value);
        }
    }

    /// <summary>
    /// Reads a value of the variable as a configuration string.
    /// </summary>
    /// <param name="value">The value of the variable, or null when it is unset.</param>
    /// <returns>The value without its surrounding white space, or null when it is null, empty or white space.</returns>
    internal static string? Read(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
