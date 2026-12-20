// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The user name and password the provider authenticates with.
/// </summary>
/// <remarks>
/// The password stays a string, which can't be zeroed, for the provider's lifetime: the host sets it as one in the
/// options. The seam copies it only into the authentication's request body, which is pinned and zeroed once it is
/// sent.
/// </remarks>
/// <param name="userName">The name of the etcd user.</param>
/// <param name="password">The password of the etcd user.</param>
// ADR-1047 rule 2. ADR-0156 rules 6 and 7 keep secret text out of a string and a field; the public option is a
// string already, so a copy here in a type that zeroes it would leave the option's string as it is.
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
