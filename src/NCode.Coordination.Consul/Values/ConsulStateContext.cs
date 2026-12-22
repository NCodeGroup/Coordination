// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Values;

/// <summary>
/// The source-generated serialization of the values that the provider keeps under a primitive's keys. It leaves out a
/// null field when it writes, and refuses a null where a field may hold none when it reads.
/// </summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true
)]
[JsonSerializable(typeof(ConsulState))]
internal sealed partial class ConsulStateContext : JsonSerializerContext;
