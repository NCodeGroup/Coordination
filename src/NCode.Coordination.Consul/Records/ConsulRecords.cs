// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;
using System.Security.Cryptography;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;
using NCode.Coordination.Consul.Values;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Records;

/// <summary>
/// What the operations on records share: the revision of a key and of a write, the record that a key holds, and a page
/// of a listing.
/// </summary>
// ADR-1014 rules 1 and 3, and ADR-1041 rules 4 to 6.
internal static class ConsulRecords
{
    /// <summary>
    /// The length of a continuation token, which is the digest of the path of the last record that a page listed.
    /// </summary>
    public const int TokenLength = 43;

    /// <summary>
    /// The message of the failure when Consul applied a write and named no index for it.
    /// </summary>
    public const string NoIndexMessage =
        "Consul applied the write but named no index for it, so the record's revision is unknown.";

    /// <summary>
    /// Returns the revision of an index that Consul reported.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <returns>The index, at least 1 and at most the largest long.</returns>
    public static Revision RevisionOf(ulong index)
    {
        var value = long.CreateSaturating(index);
        var positive = Math.Max(value, 1);

        return new Revision(positive);
    }

    /// <summary>
    /// Returns the revision of a read: its index, raised to the highest modify index of the keys it found.
    /// </summary>
    /// <param name="found">The read.</param>
    /// <returns>The revision, at least 1.</returns>
    /// <exception cref="ArgumentNullException">The read is null.</exception>
    public static Revision RevisionOf(ConsulKvRead found)
    {
        ArgumentNullException.ThrowIfNull(found);

        var highest = found.Index;
        foreach (var entry in found.Entries)
        {
            highest = Math.Max(highest, entry.ModifyIndex);
        }

        return RevisionOf(highest);
    }

    /// <summary>
    /// Returns the result of a write that Consul applied.
    /// </summary>
    /// <param name="index">The highest modify index of the transaction's results.</param>
    /// <returns>The written result, at the revision of the index.</returns>
    /// <exception cref="CoordinationException">
    /// The index is 0, so the answer named none: <c>unavailable</c> with the outcome unknown, since the write was
    /// applied.
    /// </exception>
    public static RecordWriteResult WrittenAt(ulong index)
    {
        if (index == 0)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: true,
                NoIndexMessage
            );
        }

        var revision = RevisionOf(index);

        return RecordWriteResult.Written(revision);
    }

    /// <summary>
    /// Reads the record that a key holds.
    /// </summary>
    /// <param name="keyspace">The keyspace of the record.</param>
    /// <param name="stored">The key as a read found it.</param>
    /// <returns>The record, whose revision is the key's modify index.</returns>
    /// <exception cref="ArgumentNullException">The stored key is null.</exception>
    /// <exception cref="CoordinationException">The key's value isn't one the provider wrote.</exception>
    public static StoredRecord RecordOf(Keyspace keyspace, ConsulKvEntry stored)
    {
        ArgumentNullException.ThrowIfNull(stored);

        var (key, data) = ConsulStates.ReadRecord(keyspace, stored.Value);
        var revision = RevisionOf(stored.ModifyIndex);

        return new StoredRecord(key, data, revision);
    }

    /// <summary>
    /// Returns whether a text has the shape of a continuation token.
    /// </summary>
    /// <param name="token">The text.</param>
    /// <returns>True for the unpadded Base64Url of a SHA-256 hash.</returns>
    /// <exception cref="ArgumentNullException">The token is null.</exception>
    public static bool IsToken(string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        return token.Length == TokenLength
            && Base64Url.IsValid(token, out var length)
            && length == SHA256.HashSizeInBytes;
    }

    /// <summary>
    /// Builds a page of a listing from the read of the prefix.
    /// </summary>
    /// <param name="found">The read of the prefix's path.</param>
    /// <param name="listing">What the page takes besides the read.</param>
    /// <returns>
    /// The live records whose path's digest sorts after the token, by ordinal digest, up to the limit; the token of the
    /// next page when more follow; and a revision that is the read's index raised to the highest modify index read.
    /// </returns>
    /// <exception cref="ArgumentNullException">The read or the listing is null.</exception>
    /// <exception cref="CoordinationException">
    /// An entry names no path, or a value isn't one the provider wrote, with code <c>unavailable</c> and the outcome
    /// known.
    /// </exception>
    public static RecordPage PageOf(ConsulKvRead found, ConsulRecordListing listing)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(listing);

        List<(string Digest, ConsulKvEntry Entry)> listed = new(found.Entries.Length);
        foreach (var entry in found.Entries)
        {
            // Consul names every key it lists, so an entry without a path isn't one the provider wrote.
            if (entry.Key is not { } path)
            {
                throw new CoordinationException(
                    CoordinationErrorCodes.Unavailable,
                    outcomeUnknown: false,
                    ConsulStates.UnreadableMessage
                );
            }

            if (ConsulDeadline.IsPast(entry.Flags, listing.Now))
            {
                continue;
            }

            var digest = ConsulKeys.Digest(path);
            if (listing.After is { } after && string.CompareOrdinal(digest, after) <= 0)
            {
                continue;
            }

            listed.Add((digest, entry));
        }

        listed.Sort(CompareDigests);
        var count = Math.Min(listed.Count, listing.Limit);
        var records = new StoredRecord[count];
        for (var position = 0; position < count; position++)
        {
            records[position] = RecordOf(listing.Keyspace, listed[position].Entry);
        }

        var revision = RevisionOf(found);
        var token = listed.Count > count ? listed[count - 1].Digest : null;

        return new RecordPage(revision, records) { ContinuationToken = token };
    }

    /// <summary>
    /// Orders two listed records by the digests of their paths.
    /// </summary>
    /// <param name="left">The first record, with its digest.</param>
    /// <param name="right">The second record, with its digest.</param>
    /// <returns>A negative number when the first digest sorts first, 0 when they are equal, else a positive one.</returns>
    private static int CompareDigests(
        (string Digest, ConsulKvEntry Entry) left,
        (string Digest, ConsulKvEntry Entry) right
    ) => string.CompareOrdinal(left.Digest, right.Digest);
}
