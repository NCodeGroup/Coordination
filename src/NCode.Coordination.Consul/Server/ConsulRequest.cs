// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// A request to Consul's HTTP API: its method and path, whether it writes, and the body, media type and blocking flag
/// it carries.
/// </summary>
/// <param name="method">The method of the request.</param>
/// <param name="path">The path of the request after the address, with its query.</param>
/// <param name="write">True when the request writes, so it may have taken effect when it gets no answer.</param>
// ADR-1039 rules 3 to 6.
internal readonly struct ConsulRequest(HttpMethod method, string path, bool write)
{
    /// <summary>
    /// Gets the method of the request.
    /// </summary>
    public HttpMethod Method { get; } = method;

    /// <summary>
    /// Gets the path of the request after the address, with its query.
    /// </summary>
    public string Path { get; } = path;

    /// <summary>
    /// Gets a value indicating whether the request writes, so it may have taken effect when it gets no answer.
    /// </summary>
    public bool Write { get; } = write;

    /// <summary>
    /// Gets the body of the request, which is empty when the request carries none.
    /// </summary>
    public ReadOnlyMemory<byte> Body { get; init; }

    /// <summary>
    /// Gets the media type of the body, or null when the request carries no body.
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    /// Gets a value indicating whether the request is a blocking query, which waits for a change before it answers.
    /// </summary>
    public bool Blocking { get; init; }
}
