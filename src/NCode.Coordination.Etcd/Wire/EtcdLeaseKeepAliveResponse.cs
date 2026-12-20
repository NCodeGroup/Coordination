// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The response to a request to keep a lease alive, which the JSON gateway wraps in a result.
/// </summary>
internal sealed class EtcdLeaseKeepAliveResponse
{
    /// <summary>
    /// Gets the lease as etcd holds it after the request.
    /// </summary>
    [JsonPropertyName("result")]
    public EtcdLeaseResponse? Result { get; init; }
}
