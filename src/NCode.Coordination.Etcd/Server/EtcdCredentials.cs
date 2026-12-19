// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The user name and password the provider authenticates with.
/// </summary>
/// <param name="userName">The name of the etcd user.</param>
/// <param name="password">The password of the etcd user.</param>
// ADR-1047 rule 2.
internal sealed class EtcdCredentials(string userName, string password)
{
    /// <summary>
    /// Gets the name of the etcd user.
    /// </summary>
    public string UserName { get; } = userName;

    /// <summary>
    /// Gets the password of the etcd user.
    /// </summary>
    public string Password { get; } = password;

    /// <summary>
    /// Describes the user without its password.
    /// </summary>
    /// <returns>The text <c>etcd user</c> followed by the user name.</returns>
    public override string ToString() => "etcd user " + UserName;
}
