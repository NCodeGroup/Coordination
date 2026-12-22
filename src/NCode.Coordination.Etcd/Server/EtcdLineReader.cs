// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// Reads a stream one line at a time, each line ending in a line feed, into an array from the shared pool that grows
/// up to the longest line it allows.
/// </summary>
/// <param name="stream">The stream to read, which the reader never disposes.</param>
/// <param name="maxLineBytes">The most bytes of one line, its line feed left out.</param>
/// <exception cref="ArgumentNullException">The stream is null.</exception>
/// <exception cref="ArgumentOutOfRangeException">The most bytes of a line is below 1.</exception>
// ADR-0156 rule 1 and ADR-0112: a transient buffer that holds no secret is rented from the shared pool.
internal sealed class EtcdLineReader(Stream stream, int maxLineBytes) : IDisposable
{
    /// <summary>
    /// The byte that ends a line.
    /// </summary>
    private const byte LineFeed = (byte)'\n';

    /// <summary>
    /// The bytes that the reader rents first.
    /// </summary>
    private const int FirstRentBytes = 4_096;

    /// <summary>
    /// Gets the stream to read.
    /// </summary>
    private Stream Stream { get; } = stream ?? throw new ArgumentNullException(nameof(stream));

    /// <summary>
    /// Gets the most bytes of one line, its line feed left out.
    /// </summary>
    private int MaxLineBytes { get; } =
        maxLineBytes >= 1
            ? maxLineBytes
            : throw new ArgumentOutOfRangeException(nameof(maxLineBytes), maxLineBytes, null);

    /// <summary>
    /// Gets or sets the rented array that holds the bytes read and not yet returned, or an empty array before the first
    /// read and once the reader is disposed.
    /// </summary>
    private byte[] Buffer { get; set; } = [];

    /// <summary>
    /// Gets or sets the index in <see cref="Buffer"/> of the first byte not yet returned.
    /// </summary>
    private int Start { get; set; }

    /// <summary>
    /// Gets or sets the index in <see cref="Buffer"/> just past the last byte read.
    /// </summary>
    private int End { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the reader is disposed.
    /// </summary>
    private bool Disposed { get; set; }

    /// <summary>
    /// Reads the next line.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the read.</param>
    /// <returns>
    /// The line without its line feed, which stays valid until the next read; or null when the stream ends, which drops
    /// the bytes of a line that no line feed ended.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The reader is disposed.</exception>
    /// <exception cref="InvalidDataException">A line holds more bytes than the reader allows.</exception>
    public async ValueTask<ReadOnlyMemory<byte>?> ReadLineAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);

        var scanned = Start;
        while (true)
        {
            var unscanned = Buffer.AsSpan(scanned, End - scanned);
            var found = unscanned.IndexOf(LineFeed);
            var lineEnd = found >= 0 ? scanned + found : End;
            if (lineEnd - Start > MaxLineBytes)
            {
                throw new InvalidDataException(
                    $"A line of the stream holds more than the {MaxLineBytes} bytes that the reader allows."
                );
            }

            if (found >= 0)
            {
                var line = Buffer.AsMemory(Start, lineEnd - Start);
                Start = lineEnd + 1;
                return line;
            }

            MakeRoom();
            scanned = End;
            var free = Buffer.AsMemory(End);
            var read = await Stream.ReadAsync(free, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            End += read;
        }
    }

    /// <summary>
    /// Returns the rented array to the shared pool.
    /// </summary>
    public void Dispose()
    {
        if (Disposed)
        {
            return;
        }

        Disposed = true;
        Return(Buffer);
        Buffer = [];
        Start = 0;
        End = 0;
    }

    /// <summary>
    /// Returns an array to the shared pool, unless it is the empty array that no rent gave.
    /// </summary>
    /// <param name="array">The array.</param>
    private static void Return(byte[] array)
    {
        if (array.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(array);
        }
    }

    /// <summary>
    /// Makes room after the bytes read: moves the bytes not yet returned to the start of the array, or rents a larger
    /// array, which holds at most the longest line and one byte more, the most a read needs to find that a line is too
    /// long.
    /// </summary>
    private void MakeRoom()
    {
        if (End < Buffer.Length)
        {
            return;
        }

        var pending = End - Start;
        if (Start > 0)
        {
            Buffer.AsSpan(Start, pending).CopyTo(Buffer);
            Start = 0;
            End = pending;
            return;
        }

        var wanted = Math.Max(FirstRentBytes, Buffer.Length * 2L);
        var size = (int)Math.Min(wanted, MaxLineBytes + 1L);
        var larger = ArrayPool<byte>.Shared.Rent(size);
        Buffer.AsSpan(0, End).CopyTo(larger);
        Return(Buffer);
        Buffer = larger;
    }
}
