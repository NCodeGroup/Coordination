// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Records;

/// <summary>
/// Reads several records of one keyspace in one call, as a record watch reads the records of the events queued for it.
/// </summary>
internal interface IRespRecordReader
{
    /// <summary>
    /// Reads the records of several keys of one keyspace in one call.
    /// </summary>
    /// <param name="keyspace">The keyspace of the keys.</param>
    /// <param name="keys">The keys to read, at most <see cref="RespRecordService.MaxReadKeys" />.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>For each key in order, its record, or null when it is absent.</returns>
    /// <exception cref="ArgumentNullException">The keyspace or the keys are null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// There are more than <see cref="RespRecordService.MaxReadKeys" /> keys.
    /// </exception>
    /// <exception cref="ArgumentException">A key is null or not in the keyspace.</exception>
    /// <exception cref="CoordinationException">The call failed or the reply is not one the script returns.</exception>
    ValueTask<IReadOnlyList<StoredRecord?>> ReadManyAsync(
        Keyspace keyspace,
        IReadOnlyList<CoordinationKey> keys,
        CancellationToken cancellationToken
    );
}
