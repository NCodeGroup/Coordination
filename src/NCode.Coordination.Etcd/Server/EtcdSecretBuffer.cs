// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Security.Cryptography;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// A buffer of a fixed size for bytes that hold a secret: pinned, so the garbage collector never leaves a copy of it,
/// and zeroed when it is disposed.
/// </summary>
/// <remarks>
/// Each buffer is a pinned array of its own rather than one rented from a pool of pinned arrays: only the
/// authentication uses one, which is off the hot path, and its one owner zeroes it when it is disposed.
/// </remarks>
// ADR-0156 rules 3 and 4: off hot paths, a sensitive buffer may be a pinned array from GC.AllocateArray that one owner
// zeroes, so this one needs no secure pool.
internal sealed class EtcdSecretBuffer : IBufferWriter<byte>, IDisposable
{
    /// <summary>
    /// The bytes that a JSON object of a few short properties needs besides its text.
    /// </summary>
    private const int JsonOverheadBytes = 256;

    /// <summary>
    /// The most bytes that a JSON writer may ask for, per UTF-16 character of a text: 3 bytes of UTF-8, each escaped
    /// in 6.
    /// </summary>
    private const int MaxJsonBytesPerCharacter = 18;

    /// <summary>
    /// Initializes a new instance of the <see cref="EtcdSecretBuffer"/> class.
    /// </summary>
    /// <param name="capacity">The size of the buffer, in bytes.</param>
    /// <exception cref="ArgumentOutOfRangeException">The size is not positive.</exception>
    public EtcdSecretBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        Buffer = GC.AllocateArray<byte>(capacity, pinned: true);
    }

    /// <summary>
    /// Gets the pinned array that holds the bytes.
    /// </summary>
    private byte[] Buffer { get; }

    /// <summary>
    /// Gets how many bytes were written.
    /// </summary>
    public int WrittenCount { get; private set; }

    /// <summary>
    /// Gets the bytes written.
    /// </summary>
    public ReadOnlyMemory<byte> WrittenMemory => Buffer.AsMemory(0, WrittenCount);

    /// <summary>
    /// Gets the size of the buffer, in bytes.
    /// </summary>
    public int Capacity => Buffer.Length;

    /// <summary>
    /// Creates a buffer large enough for a JSON object whose texts hold a number of characters.
    /// </summary>
    /// <param name="characters">The UTF-16 characters of every name and text of the object.</param>
    /// <returns>The buffer.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The count is negative.</exception>
    public static EtcdSecretBuffer ForJson(int characters)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characters);

        var capacity = checked(JsonOverheadBytes + (MaxJsonBytesPerCharacter * characters));
        return new EtcdSecretBuffer(capacity);
    }

    /// <inheritdoc />
    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Buffer.Length - WrittenCount);

        WrittenCount += count;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The buffer has fewer free bytes than asked for.</exception>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);

        var free = Buffer.Length - WrittenCount;
        if (free == 0 || sizeHint > free)
        {
            throw new InvalidOperationException(
                "The buffer for a secret has fewer free bytes than asked for, and it never grows."
            );
        }

        return Buffer.AsMemory(WrittenCount);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The buffer has fewer free bytes than asked for.</exception>
    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

    /// <summary>
    /// Zeroes every byte of the buffer.
    /// </summary>
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(Buffer);
        WrittenCount = 0;
    }
}
