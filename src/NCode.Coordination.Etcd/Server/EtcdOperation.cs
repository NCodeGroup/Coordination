// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization.Metadata;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Describes one kind of request to etcd's JSON gateway: its path, how its request and answer are serialized, whether
/// it writes, how many bytes of keys and values a request carries and whether a request names a lease.
/// </summary>
/// <typeparam name="TRequest">The type of the request.</typeparam>
/// <typeparam name="TResponse">The type of the answer.</typeparam>
// ADR-1047 rules 3 and 5.
internal sealed class EtcdOperation<TRequest, TResponse>
    where TResponse : class
{
    /// <summary>
    /// Gets the path of the request, relative to the endpoint.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the serialization metadata of the request.
    /// </summary>
    public required JsonTypeInfo<TRequest> RequestInfo { get; init; }

    /// <summary>
    /// Gets the serialization metadata of the answer.
    /// </summary>
    public required JsonTypeInfo<TResponse> ResponseInfo { get; init; }

    /// <summary>
    /// Gets a value indicating whether the request writes, so it may have taken effect when it fails.
    /// </summary>
    public required bool Write { get; init; }

    /// <summary>
    /// Gets the function that measures the bytes of keys and values a request carries.
    /// </summary>
    public required Func<TRequest, long> Measure { get; init; }

    /// <summary>
    /// Gets the function that tells whether a request names a lease, so that a 404 means the lease is gone.
    /// </summary>
    public required Func<TRequest, bool> NamesLease { get; init; }
}
