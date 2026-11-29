// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Records;

/// <summary>
/// A write (<c>w</c>) or a delete (<c>d</c>) of a record a watch covers, at its event's revision.
/// </summary>
/// <param name="Kind">The kind of the change: <c>w</c> or <c>d</c>.</param>
/// <param name="Key">The key of the record.</param>
/// <param name="Revision">The revision of the event that carried the change.</param>
internal readonly record struct RespWatchChange(char Kind, CoordinationKey Key, Revision Revision);
