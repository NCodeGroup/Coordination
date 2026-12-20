// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The source-generated serialization of the messages that etcd's JSON gateway reads and writes. It writes 64-bit
/// numbers as strings, reads them as numbers or strings, and omits a default value, as the gateway's own encoding does.
/// A list the gateway omits reads as empty, and a null for a member that holds no null fails the read.
/// </summary>
// ADR-1047 rule 1.
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString,
    PropertyNameCaseInsensitive = true,
    RespectNullableAnnotations = true
)]
[JsonSerializable(typeof(EtcdRangeRequest))]
[JsonSerializable(typeof(EtcdRangeResponse))]
[JsonSerializable(typeof(EtcdPutRequest))]
[JsonSerializable(typeof(EtcdPutResponse))]
[JsonSerializable(typeof(EtcdDeleteRangeRequest))]
[JsonSerializable(typeof(EtcdDeleteRangeResponse))]
[JsonSerializable(typeof(EtcdErrorResponse))]
[JsonSerializable(typeof(EtcdStatusRequest))]
[JsonSerializable(typeof(EtcdStatusResponse))]
[JsonSerializable(typeof(EtcdTxnRequest))]
[JsonSerializable(typeof(EtcdTxnResponse))]
[JsonSerializable(typeof(EtcdLeaseRequest))]
[JsonSerializable(typeof(EtcdLeaseResponse))]
[JsonSerializable(typeof(EtcdLeaseKeepAliveResponse))]
[JsonSerializable(typeof(EtcdAuthenticateRequest))]
[JsonSerializable(typeof(EtcdAuthenticateResponse))]
[JsonSerializable(typeof(EtcdMemberListRequest))]
[JsonSerializable(typeof(EtcdMemberListResponse))]
internal sealed partial class EtcdJsonContext : JsonSerializerContext;
