// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// What a page of a listing of records takes besides the read of its prefix: the keyspace, the instant, the limit and
/// the token of the page before.
/// </summary>
internal sealed class ConsulRecordListing
{
    /// <summary>
    /// Gets the keyspace of the records.
    /// </summary>
    public required Keyspace Keyspace { get; init; }

    /// <summary>
    /// Gets the instant that the page leaves out the records past, as Unix milliseconds, read before the read was
    /// sent.
    /// </summary>
    public required long Now { get; init; }

    /// <summary>
    /// Gets the most records of the page, which is at least 1.
    /// </summary>
    public required int Limit { get; init; }

    /// <summary>
    /// Gets the token of the page before, or null for the first page.
    /// </summary>
    public string? After { get; init; }
}
