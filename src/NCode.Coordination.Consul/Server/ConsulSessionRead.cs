// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The answer to a read of a session. The provider reads no session yet: the primitives that keep a session read it
/// once they are built.
/// </summary>
/// <param name="Session">The session the read found, which is null when it does not exist.</param>
/// <param name="Index">The index Consul reported for the read, or 0 when it reported none.</param>
// ADR-1039 rules 3 and 5.
internal sealed record ConsulSessionRead(ConsulSession? Session, ulong Index);
