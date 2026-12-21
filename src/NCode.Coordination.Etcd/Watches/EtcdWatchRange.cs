// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Watches;

/// <summary>
/// The keys that a watch covers: one key, or the keys from a first key up to an end.
/// </summary>
/// <param name="Key">The one key, or the first key of the range.</param>
/// <param name="RangeEnd">The end of the range, exclusive, or null for one key.</param>
internal sealed record EtcdWatchRange(byte[] Key, byte[]? RangeEnd);
