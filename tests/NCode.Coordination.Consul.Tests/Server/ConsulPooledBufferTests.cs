// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulPooledBufferTests
{
    private static void Write(ConsulPooledBuffer buffer, ReadOnlySpan<byte> bytes)
    {
        var span = buffer.GetSpan(bytes.Length);
        bytes.CopyTo(span);
        buffer.Advance(bytes.Length);
    }

    #region WrittenMemory Property Tests

    [Fact]
    public void WrittenMemory_AfterAWrite_HoldsTheWrittenBytes()
    {
        using var buffer = new ConsulPooledBuffer();

        Write(buffer, "body"u8);

        var written = buffer.WrittenMemory.ToArray();
        var expected = "body"u8.ToArray();
        Assert.Equal(expected, written);
    }

    #endregion

    #region GetMemory Tests

    [Fact]
    public void GetMemory_HintOverTheFreeBytes_ReturnsAtLeastTheHint()
    {
        using var buffer = new ConsulPooledBuffer();

        var memory = buffer.GetMemory(10_000);

        Assert.InRange(memory.Length, 10_000, int.MaxValue);
    }

    [Fact]
    public void GetMemory_AfterGrowing_KeepsTheWrittenBytes()
    {
        using var buffer = new ConsulPooledBuffer();
        var first = new byte[4_096];
        first.AsSpan().Fill(7);
        Write(buffer, first);

        Write(buffer, [9]);

        var written = buffer.WrittenMemory.ToArray();
        byte[] expected = [.. first, 9];
        Assert.Equal(expected, written);
    }

    [Fact]
    public void GetMemory_NegativeHint_Throws()
    {
        using var buffer = new ConsulPooledBuffer();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => buffer.GetMemory(-1));

        Assert.Equal("sizeHint", exception.ParamName);
    }

    [Fact]
    public void GetMemory_HintOverTheLongestArray_Throws()
    {
        using var buffer = new ConsulPooledBuffer();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            buffer.GetMemory(int.MaxValue)
        );

        Assert.Equal("The buffer can't grow past the longest array.", exception.Message);
    }

    [Fact]
    public void GetMemory_AfterDispose_Throws()
    {
        var buffer = new ConsulPooledBuffer();
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.GetMemory());
    }

    #endregion

    #region GetSpan Tests

    [Fact]
    public void GetSpan_HintOverTheFreeBytes_ReturnsAtLeastTheHint()
    {
        using var buffer = new ConsulPooledBuffer();

        var span = buffer.GetSpan(10_000);

        Assert.InRange(span.Length, 10_000, int.MaxValue);
    }

    [Fact]
    public void GetSpan_AfterDispose_Throws()
    {
        var buffer = new ConsulPooledBuffer();
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.GetSpan());
    }

    #endregion

    #region Advance Tests

    [Fact]
    public void Advance_PastTheFreeBytes_Throws()
    {
        using var buffer = new ConsulPooledBuffer();
        var free = buffer.GetMemory().Length;

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(free + 1));

        Assert.Equal("count", exception.ParamName);
    }

    [Fact]
    public void Advance_Negative_Throws()
    {
        using var buffer = new ConsulPooledBuffer();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(-1));

        Assert.Equal("count", exception.ParamName);
    }

    [Fact]
    public void Advance_AfterDispose_Throws()
    {
        var buffer = new ConsulPooledBuffer();
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.Advance(0));
    }

    #endregion

    #region ResetWrittenCount Tests

    [Fact]
    public void ResetWrittenCount_AfterAWrite_EmptiesTheBuffer()
    {
        using var buffer = new ConsulPooledBuffer();
        Write(buffer, "body"u8);

        buffer.ResetWrittenCount();

        Assert.Equal(0, buffer.WrittenCount);
    }

    [Fact]
    public void ResetWrittenCount_ThenAWrite_HoldsOnlyTheNewBytes()
    {
        using var buffer = new ConsulPooledBuffer();
        Write(buffer, "first"u8);
        buffer.ResetWrittenCount();

        Write(buffer, "next"u8);

        var written = buffer.WrittenMemory.ToArray();
        var expected = "next"u8.ToArray();
        Assert.Equal(expected, written);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_AfterAWrite_EmptiesTheBuffer()
    {
        var buffer = new ConsulPooledBuffer();
        Write(buffer, "body"u8);

        buffer.Dispose();

        Assert.Equal(0, buffer.WrittenCount);
    }

    [Fact]
    public void Dispose_Twice_ThrowsNothing()
    {
        var buffer = new ConsulPooledBuffer();
        buffer.Dispose();

        var exception = Record.Exception(buffer.Dispose);

        Assert.Null(exception);
    }

    #endregion
}
