// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Etcd.Values;

/// <summary>
/// The source-generated serialization of the values that the provider keeps under a primitive's keys. It writes a
/// 64-bit number as a number, unlike <see cref="Wire.EtcdJsonContext"/>, which writes it as a string.
/// </summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true
)]
[JsonSerializable(typeof(EtcdState))]
internal sealed partial class EtcdStateContext : JsonSerializerContext;
