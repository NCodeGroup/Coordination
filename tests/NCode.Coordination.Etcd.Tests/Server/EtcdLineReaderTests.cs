// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdLineReaderTests
{
    private static async ValueTask<List<string>> ReadAllAsync(
        EtcdLineReader reader,
        CancellationToken cancellationToken
    )
    {
        var lines = new List<string>();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            var text = Encoding.UTF8.GetString(line.Span);
            lines.Add(text);
        }

        return lines;
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullStream_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new EtcdLineReader(null!, 16));

        Assert.Equal("stream", exception.ParamName);
    }

    [Fact]
    public void Constructor_NoRoomForALine_Throws()
    {
        using var stream = new MemoryStream();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new EtcdLineReader(stream, 0)
        );

        Assert.Equal("maxLineBytes", exception.ParamName);
    }

    #endregion

    #region ReadLineAsync Tests

    [Fact]
    public async Task ReadLineAsync_LinesThatArriveAByteAtATime_ReadsEachLine()
    {
        var bytes = "one\ntwo\n\nthree\n"u8.ToArray();
        using var stream = new TrickleStream(bytes);
        using var reader = new EtcdLineReader(stream, 16);

        var lines = await ReadAllAsync(reader, TestContext.Current.CancellationToken);

        Assert.Equal(["one", "two", "", "three"], lines);
    }

    [Fact]
    public async Task ReadLineAsync_ALastLineWithoutALineFeed_DropsIt()
    {
        var bytes = "one\ntwo"u8.ToArray();
        using var stream = new MemoryStream(bytes);
        using var reader = new EtcdLineReader(stream, 16);

        var lines = await ReadAllAsync(reader, TestContext.Current.CancellationToken);

        Assert.Equal(["one"], lines);
    }

    [Fact]
    public async Task ReadLineAsync_LinesLongerThanTheFirstRent_GrowsAndReadsEach()
    {
        var first = new string('a', 10_000);
        var second = new string('b', 5_000);
        var bytes = Encoding.UTF8.GetBytes(first + "\n" + second + "\n");
        using var stream = new TrickleStream(bytes, 3_000);
        using var reader = new EtcdLineReader(stream, 10_000);

        var lines = await ReadAllAsync(reader, TestContext.Current.CancellationToken);

        Assert.Equal([first, second], lines);
    }

    [Fact]
    public async Task ReadLineAsync_ALineAtTheLimit_ReadsIt()
    {
        var bytes = "abcd\n"u8.ToArray();
        using var stream = new MemoryStream(bytes);
        using var reader = new EtcdLineReader(stream, 4);

        var lines = await ReadAllAsync(reader, TestContext.Current.CancellationToken);

        Assert.Equal(["abcd"], lines);
    }

    [Fact]
    public async Task ReadLineAsync_ALineOverTheLimitInOneRead_Throws()
    {
        var bytes = "abcde\n"u8.ToArray();
        using var stream = new MemoryStream(bytes);
        using var reader = new EtcdLineReader(stream, 4);

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await reader.ReadLineAsync(TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ReadLineAsync_ALineOverTheLimitThatNeverEnds_Throws()
    {
        var bytes = new byte[10_000];
        Array.Fill(bytes, (byte)'a');
        using var stream = new TrickleStream(bytes, 1_000);
        using var reader = new EtcdLineReader(stream, 4_500);

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await reader.ReadLineAsync(TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ReadLineAsync_WhenDisposed_Throws()
    {
        using var stream = new MemoryStream();
        var reader = new EtcdLineReader(stream, 16);
        reader.Dispose();
        reader.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await reader.ReadLineAsync(TestContext.Current.CancellationToken)
        );
    }

    #endregion

    /// <summary>
    /// A stream that hands out its bytes a few at a time, as a network does.
    /// </summary>
    private sealed class TrickleStream(byte[] bytes, int chunk = 1) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            var size = Math.Min(buffer.Length, chunk);
            var part = buffer[..size];
            return base.ReadAsync(part, cancellationToken);
        }
    }
}
