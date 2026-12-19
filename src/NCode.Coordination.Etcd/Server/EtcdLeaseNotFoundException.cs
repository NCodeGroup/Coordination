// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The failure of a request whose lease etcd no longer knows, which the seam's caller handles and never lets reach a
/// caller of the provider.
/// </summary>
/// <param name="message">What etcd answered.</param>
// ADR-1047 rule 5.
internal sealed class EtcdLeaseNotFoundException(string message) : Exception(message);
