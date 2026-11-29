// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;

namespace NCode.Coordination.Resp.Records.Tests;

/// <summary>
/// A record service that writes a record again before each of its first reads, so that a watch which reads the record
/// finds it at a later revision than the one that woke the watch.
/// </summary>
/// <param name="inner">The record service that every member delegates to.</param>
/// <param name="lifetime">The lifetime that each rewrite gives the record.</param>
/// <param name="rewrites">How many reads write the record again first.</param>
internal sealed class RewritingRecordService(
    IRecordService inner,
    RecordLifetime lifetime,
    int rewrites
) : IRecordService
{
    /// <summary>
    /// The number of reads that have begun.
    /// </summary>
    private int _reads;

    /// <summary>
    /// Gets the record service that every member delegates to.
    /// </summary>
    private IRecordService Inner { get; } = inner;

    /// <summary>
    /// Gets the lifetime that each rewrite gives the record.
    /// </summary>
    private RecordLifetime Lifetime { get; } = lifetime;

    /// <summary>
    /// Gets how many reads write the record again first.
    /// </summary>
    private int Rewrites { get; } = rewrites;

    /// <inheritdoc />
    public ValueTask<RecordWriteResult> CreateAsync(
        CoordinationKey key,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime,
        OperationOptions? options,
        CancellationToken cancellationToken
    ) => Inner.CreateAsync(key, value, lifetime, options, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<StoredRecord?> ReadAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        var number = Interlocked.Increment(ref _reads);
        if (number <= Rewrites)
        {
            var current = await Inner.ReadAsync(key, options, cancellationToken);
            if (current is not null)
            {
                var text = string.Create(CultureInfo.InvariantCulture, $"rewrite-{number}");
                var value = Encoding.UTF8.GetBytes(text);
                await Inner.CompareAndSwapAsync(
                    key,
                    current.Revision,
                    value,
                    Lifetime,
                    options,
                    cancellationToken
                );
            }
        }

        return await Inner.ReadAsync(key, options, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<RecordWriteResult> CompareAndSwapAsync(
        CoordinationKey key,
        Revision expected,
        ReadOnlyMemory<byte> value,
        RecordLifetime lifetime,
        OperationOptions? options,
        CancellationToken cancellationToken
    ) => Inner.CompareAndSwapAsync(key, expected, value, lifetime, options, cancellationToken);

    /// <inheritdoc />
    public ValueTask<RecordDeleteStatus> CompareAndDeleteAsync(
        CoordinationKey key,
        Revision expected,
        OperationOptions? options,
        CancellationToken cancellationToken
    ) => Inner.CompareAndDeleteAsync(key, expected, options, cancellationToken);

    /// <inheritdoc />
    public ValueTask<StoredRecord?> TakeAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    ) => Inner.TakeAsync(key, options, cancellationToken);

    /// <inheritdoc />
    public ValueTask<RecordPage> ListAsync(
        CoordinationKey prefix,
        RecordPageRequest page,
        OperationOptions? options,
        CancellationToken cancellationToken
    ) => Inner.ListAsync(prefix, page, options, cancellationToken);
}
