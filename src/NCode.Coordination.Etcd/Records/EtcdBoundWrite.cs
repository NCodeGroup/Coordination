// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Records;

/// <summary>
/// A write of a record that binds it to a session.
/// </summary>
/// <param name="Key">The record's key.</param>
/// <param name="Session">The session that the record is bound to.</param>
/// <param name="Name">The etcd key of the record.</param>
/// <param name="Envelope">The envelope that the write puts.</param>
internal sealed record EtcdBoundWrite(
    CoordinationKey Key,
    SessionId Session,
    byte[] Name,
    byte[] Envelope
);
