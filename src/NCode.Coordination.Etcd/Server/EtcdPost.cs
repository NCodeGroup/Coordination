// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The values of one post to etcd's JSON gateway: where it goes, what it carries and how its failure is classified.
/// </summary>
/// <remarks>
/// A struct, not a record, so no generated <c>ToString</c> prints the token it carries.
/// </remarks>
/// <param name="path">The path of the request, relative to the endpoint.</param>
/// <param name="body">The JSON body of the request.</param>
/// <param name="write">True when the request writes, so it may have taken effect when it fails.</param>
internal readonly struct EtcdPost(string path, ReadOnlyMemory<byte> body, bool write)
{
    /// <summary>
    /// Gets the path of the request, relative to the endpoint.
    /// </summary>
    public string Path { get; } = path;

    /// <summary>
    /// Gets the JSON body of the request.
    /// </summary>
    public ReadOnlyMemory<byte> Body { get; } = body;

    /// <summary>
    /// Gets a value indicating whether the request writes, so it may have taken effect when it fails.
    /// </summary>
    public bool Write { get; } = write;

    /// <summary>
    /// Gets the token that the post sends, or null to send none.
    /// </summary>
    public string? Authorization { get; init; }

    /// <summary>
    /// Gets a value indicating whether the request names a lease, so that a 404 means the lease is gone.
    /// </summary>
    public bool NamesLease { get; init; }

    /// <summary>
    /// Gets the index in the settings' endpoints of the endpoint that the post goes to, or null for the current one.
    /// </summary>
    public int? Endpoint { get; init; }
}
