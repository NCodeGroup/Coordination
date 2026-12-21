// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// A growable buffer for bytes that hold no secret, rented from the shared array pool and returned to it when it is
/// disposed.
/// </summary>
// ADR-0156 rule 1 and ADR-0112: a transient buffer that holds no secret is rented from the shared pool.
internal sealed class ConsulPooledBuffer : IBufferWriter<byte>, IDisposable
{
    /// <summary>
    /// The bytes that the buffer rents first.
    /// </summary>
    private const int FirstRentBytes = 4_096;

    /// <summary>
    /// Gets or sets the rented array that holds the bytes, which is empty once the buffer is disposed.
    /// </summary>
    private byte[] Buffer { get; set; } = ArrayPool<byte>.Shared.Rent(FirstRentBytes);

    /// <summary>
    /// Gets or sets a value indicating whether the buffer is disposed.
    /// </summary>
    private bool Disposed { get; set; }

    /// <summary>
    /// Gets how many bytes were written.
    /// </summary>
    public int WrittenCount { get; private set; }

    /// <summary>
    /// Gets the bytes written.
    /// </summary>
    public ReadOnlyMemory<byte> WrittenMemory => Buffer.AsMemory(0, WrittenCount);

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">The buffer is disposed.</exception>
    public void Advance(int count)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Buffer.Length - WrittenCount);

        WrittenCount += count;
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">The buffer is disposed.</exception>
    /// <exception cref="InvalidOperationException">The bytes asked for don't fit in the longest array.</exception>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);

        var needed = Math.Max(sizeHint, 1);
        if (Buffer.Length - WrittenCount < needed)
        {
            Grow(needed);
        }

        return Buffer.AsMemory(WrittenCount);
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">The buffer is disposed.</exception>
    /// <exception cref="InvalidOperationException">The bytes asked for don't fit in the longest array.</exception>
    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

    /// <summary>
    /// Forgets the bytes written, so the buffer takes new ones from its start, in the array it holds.
    /// </summary>
    public void ResetWrittenCount() => WrittenCount = 0;

    /// <summary>
    /// Returns the rented array to the shared pool.
    /// </summary>
    public void Dispose()
    {
        Disposed = true;
        var rented = Buffer;
        Buffer = [];
        WrittenCount = 0;
        if (rented.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Rents an array at least twice as large, copies the written bytes into it and returns the old one.
    /// </summary>
    /// <param name="needed">The free bytes that the buffer must have.</param>
    /// <exception cref="InvalidOperationException">The bytes asked for don't fit in the longest array.</exception>
    private void Grow(int needed)
    {
        if (needed > Array.MaxLength - WrittenCount)
        {
            throw new InvalidOperationException("The buffer can't grow past the longest array.");
        }

        var doubled = Math.Min(2L * Buffer.Length, Array.MaxLength);
        var size = (int)Math.Max(doubled, WrittenCount + needed);
        var grown = ArrayPool<byte>.Shared.Rent(size);
        var written = Buffer.AsSpan(0, WrittenCount);
        written.CopyTo(grown);
        ArrayPool<byte>.Shared.Return(Buffer);
        Buffer = grown;
    }
}
