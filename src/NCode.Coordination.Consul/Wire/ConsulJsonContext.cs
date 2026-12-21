// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace NCode.Coordination.Consul.Wire;

/// <summary>
/// The source-generated serialization of the messages that Consul's HTTP API reads and writes. It omits a default value
/// when it writes, and reads the fields that a message holds, dropping every other field.
/// </summary>
// ADR-1039 rule 1.
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(ConsulKvEntry[]))]
[JsonSerializable(typeof(ConsulTxnOperation[]))]
[JsonSerializable(typeof(ConsulTxnResponse))]
[JsonSerializable(typeof(ConsulSessionCreateRequest))]
[JsonSerializable(typeof(ConsulSessionCreateResponse))]
[JsonSerializable(typeof(ConsulSession[]))]
[JsonSerializable(typeof(ConsulVersion))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
internal sealed partial class ConsulJsonContext : JsonSerializerContext;
