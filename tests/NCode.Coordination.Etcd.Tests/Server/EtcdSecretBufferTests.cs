// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdSecretBufferTests
{
    private static void Write(EtcdSecretBuffer buffer, ReadOnlySpan<byte> bytes)
    {
        var span = buffer.GetSpan(bytes.Length);
        bytes.CopyTo(span);
        buffer.Advance(bytes.Length);
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_ZeroCapacity_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new EtcdSecretBuffer(0));

        Assert.Equal("capacity", exception.ParamName);
    }

    [Fact]
    public void Constructor_NegativeCapacity_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new EtcdSecretBuffer(-1));

        Assert.Equal("capacity", exception.ParamName);
    }

    #endregion

    #region Capacity Property Tests

    [Fact]
    public void Capacity_AfterConstruction_IsTheSizeAskedFor()
    {
        using var buffer = new EtcdSecretBuffer(16);

        Assert.Equal(16, buffer.Capacity);
    }

    #endregion

    #region WrittenMemory Property Tests

    [Fact]
    public void WrittenMemory_AfterAWrite_HoldsTheWrittenBytes()
    {
        using var buffer = new EtcdSecretBuffer(16);

        Write(buffer, "secret"u8);

        var written = buffer.WrittenMemory.ToArray();
        var expected = "secret"u8.ToArray();
        Assert.Equal(expected, written);
        Assert.Equal(6, buffer.WrittenCount);
    }

    #endregion

    #region GetMemory Tests

    [Fact]
    public void GetMemory_HintOverTheFreeBytes_Throws()
    {
        using var buffer = new EtcdSecretBuffer(8);
        Write(buffer, "secret"u8);

        var exception = Assert.Throws<InvalidOperationException>(() => buffer.GetMemory(3));

        Assert.Equal(
            "The buffer for a secret has fewer free bytes than asked for, and it never grows.",
            exception.Message
        );
    }

    [Fact]
    public void GetMemory_HintOfTheFreeBytes_ReturnsThem()
    {
        using var buffer = new EtcdSecretBuffer(8);
        Write(buffer, "secret"u8);

        var memory = buffer.GetMemory(2);

        Assert.Equal(2, memory.Length);
    }

    [Fact]
    public void GetMemory_NegativeHint_Throws()
    {
        using var buffer = new EtcdSecretBuffer(8);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => buffer.GetMemory(-1));

        Assert.Equal("sizeHint", exception.ParamName);
    }

    #endregion

    #region Advance Tests

    [Fact]
    public void Advance_PastTheCapacity_Throws()
    {
        using var buffer = new EtcdSecretBuffer(4);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(5));

        Assert.Equal("count", exception.ParamName);
    }

    [Fact]
    public void Advance_Negative_Throws()
    {
        using var buffer = new EtcdSecretBuffer(4);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(-1));

        Assert.Equal("count", exception.ParamName);
    }

    [Fact]
    public void Advance_ExactlyTheFreeBytes_CountsThemWritten()
    {
        using var buffer = new EtcdSecretBuffer(8);
        Write(buffer, "secret"u8);

        buffer.Advance(2);

        Assert.Equal(8, buffer.WrittenCount);
    }

    #endregion

    #region ForJson Tests

    [Fact]
    public void ForJson_PasswordOfCharactersEscapedInSixBytes_HoldsTheWholeJson()
    {
        var password = new string('\u20ac', 500);
        var request = new EtcdAuthenticateRequest { Name = "coordinator", Password = password };
        var characters = request.Name.Length + password.Length;
        using var buffer = EtcdSecretBuffer.ForJson(characters);

        using (var writer = new Utf8JsonWriter(buffer))
        {
            JsonSerializer.Serialize(
                writer,
                request,
                EtcdJsonContext.Default.EtcdAuthenticateRequest
            );
        }

        var written = buffer.WrittenMemory.Span;
        var read = JsonSerializer.Deserialize(
            written,
            EtcdJsonContext.Default.EtcdAuthenticateRequest
        );
        Assert.NotNull(read);
        Assert.Equal(password, read.Password);
    }

    [Fact]
    public void ForJson_NegativeCharacters_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            EtcdSecretBuffer.ForJson(-1)
        );

        Assert.Equal("characters", exception.ParamName);
    }

    #endregion

    #region Dispose Tests

    [Fact]
    public void Dispose_AfterAWrite_ZeroesTheBytes()
    {
        var buffer = new EtcdSecretBuffer(16);
        Write(buffer, "secret"u8);
        var written = buffer.WrittenMemory;

        buffer.Dispose();

        var bytes = written.ToArray();
        var zeroed = new byte[6];
        Assert.Equal(zeroed, bytes);
        Assert.Equal(0, buffer.WrittenCount);
    }

    #endregion
}
