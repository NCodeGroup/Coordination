// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Wire;

/// <summary>
/// The source-generated serialization of the messages that etcd's JSON gateway reads and writes. It writes 64-bit
/// numbers as strings, reads them as numbers or strings, and omits a default value, as the gateway's own encoding does.
/// </summary>
/// <remarks>
/// <para>
/// The generated reader sets every <c>init</c> property of a message, to null for a field the gateway omits, so the
/// <c>init</c> accessor of each array reads that null as an empty array. A null that the gateway writes for a member
/// that holds no null fails the read before any accessor sees it.
/// </para>
/// <para>
/// A message holds only the fields that the provider reads or writes, and the reader drops every other field, such
/// as one that a later etcd release adds: the provider never writes an answer back, so no message keeps the fields
/// it drops in a <c>[JsonExtensionData]</c> member.
/// </para>
/// </remarks>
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
[JsonSerializable(typeof(EtcdWatchRequest))]
[JsonSerializable(typeof(EtcdWatchMessage))]
internal sealed partial class EtcdJsonContext : JsonSerializerContext;
