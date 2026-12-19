// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace NCode.Coordination.Etcd.Keys.Tests;

public sealed class EtcdKeysTests
{
    private const string Prefix = "p/";

    private static Keyspace Keyspace { get; } = new("prod", "tcell", 7);

    private static EtcdKeys CreateKeys() => new(Prefix);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static bool InRange(byte[] start, byte[] end, byte[] candidate) =>
        candidate.AsSpan().SequenceCompareTo(start) >= 0
        && candidate.AsSpan().SequenceCompareTo(end) < 0;

    #region Constructor Tests

    [Fact]
    public void Constructor_NullPrefix_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new EtcdKeys(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("p")]
    [InlineData("a b/")]
    [InlineData("p~/")]
    public void Constructor_InvalidPrefix_Throws(string prefix)
    {
        var exception = Assert.Throws<ArgumentException>(() => new EtcdKeys(prefix));

        Assert.Equal(EtcdKeys.PrefixMessage, exception.Message[..EtcdKeys.PrefixMessage.Length]);
    }

    [Fact]
    public void Constructor_PrefixOf129Characters_Throws()
    {
        var prefix = new string('p', 128) + "/";

        Assert.Throws<ArgumentException>(() => new EtcdKeys(prefix));
    }

    [Fact]
    public void Constructor_PrefixOf128Characters_IsKept()
    {
        var prefix = new string('p', 127) + "/";

        var keys = new EtcdKeys(prefix);

        Assert.Equal(prefix, keys.Prefix);
    }

    [Fact]
    public void Constructor_SingleSlash_IsKept()
    {
        var keys = new EtcdKeys("/");

        Assert.Equal("/", keys.Prefix);
    }

    #endregion

    #region DefaultPrefix Property Tests

    [Fact]
    public void DefaultPrefix_Always_IsValid()
    {
        Assert.True(EtcdKeys.IsValidPrefix(EtcdKeys.DefaultPrefix));
    }

    #endregion

    #region IsValidPrefix Tests

    [Fact]
    public void IsValidPrefix_Null_ReturnsFalse()
    {
        Assert.False(EtcdKeys.IsValidPrefix(null));
    }

    [Fact]
    public void IsValidPrefix_TrailingNewline_ReturnsFalse()
    {
        Assert.False(EtcdKeys.IsValidPrefix("p/\n"));
    }

    #endregion

    #region EncodeSegment Tests

    [Fact]
    public void EncodeSegment_TextWithReservedCharacters_EscapesEachUtf8Byte()
    {
        var segment = KeySegment.FromString("aZ9-._ /~\u00e9");

        var encoded = EtcdKeys.EncodeSegment(segment);

        Assert.Equal("taZ9-._~20~2F~7E~C3~A9", encoded);
    }

    [Fact]
    public void EncodeSegment_Text64Characters_StaysText()
    {
        var text = new string('a', 64);
        var segment = KeySegment.FromString(text);

        var encoded = EtcdKeys.EncodeSegment(segment);

        Assert.Equal("t" + text, encoded);
    }

    [Fact]
    public void EncodeSegment_Text65Characters_IsItsDigest()
    {
        var segment = KeySegment.FromString(new string('a', 65));

        var encoded = EtcdKeys.EncodeSegment(segment);

        Assert.Equal("hY1NhxIu56rFBmOduqKt_GkFoXWrWKqkUbTAdTxfrCuA", encoded);
    }

    [Fact]
    public void EncodeSegment_EscapedTextOver64Characters_IsItsDigest()
    {
        var segment = KeySegment.FromString(new string('\u20ac', 8));

        var encoded = EtcdKeys.EncodeSegment(segment);

        Assert.StartsWith("h", encoded, StringComparison.Ordinal);
        Assert.Equal(44, encoded.Length);
    }

    [Fact]
    public void EncodeSegment_Number_IsNAndTheDecimal()
    {
        var segment = KeySegment.FromInt64(-42);

        var encoded = EtcdKeys.EncodeSegment(segment);

        Assert.Equal("n-42", encoded);
    }

    [Fact]
    public void EncodeSegment_Uuid_IsUAndThirtyTwoHexDigits()
    {
        var segment = KeySegment.FromGuid(Guid.Parse("0A1B2C3D-4E5F-6071-8293-A4B5C6D7E8F9"));

        var encoded = EtcdKeys.EncodeSegment(segment);

        Assert.Equal("u0a1b2c3d4e5f60718293a4b5c6d7e8f9", encoded);
    }

    [Fact]
    public void EncodeSegment_NullSegment_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => EtcdKeys.EncodeSegment(null!));
    }

    #endregion

    #region ForKeyspace Tests

    [Fact]
    public void ForKeyspace_Keyspace_IsPrefixClusterAndSegments()
    {
        var keys = CreateKeys();

        var name = keys.ForKeyspace(Keyspace);

        Assert.Equal("p/prod/ttcell/n7/", Text(name));
    }

    #endregion

    #region ForPrimitive Tests

    [Fact]
    public void ForPrimitive_Tag_AddsTheTag()
    {
        var keys = CreateKeys();

        var name = keys.ForPrimitive(Keyspace, EtcdKeys.Records);

        Assert.Equal("p/prod/ttcell/n7/_r/", Text(name));
    }

    [Fact]
    public void ForPrimitive_InvalidTag_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentException>(() => keys.ForPrimitive(Keyspace, "r"));

        Assert.Equal("tag", exception.ParamName);
    }

    #endregion

    #region ForKey Tests

    [Fact]
    public void ForKey_Key_AddsEachSegment()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("a", 2L);

        var name = keys.ForKey(key, EtcdKeys.Records);

        Assert.Equal("p/prod/ttcell/n7/_r/ta/n2/", Text(name));
    }

    [Fact]
    public void ForKey_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("a");

        var exception = Assert.Throws<ArgumentException>(() => keys.ForKey(key, "r"));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForKey_LongestKey_IsUnder2048Bytes()
    {
        var keys = new EtcdKeys(new string('p', 127) + "/");
        var long256 = new string('\u20ac', 256);
        var keyspaceSegments = Enumerable
            .Range(0, Keyspace.MaxSegments)
            .Select(_ => KeySegment.FromString(long256));
        var keySegments = Enumerable
            .Range(0, CoordinationKey.MaxSegments)
            .Select(_ => KeySegment.FromString(long256))
            .ToArray();
        var keyspace = new Keyspace(new string('c', Keyspace.MaxClusterLength), keyspaceSegments);
        var key = keyspace.CreateKey(keySegments);

        var name = keys.ForKey(key, EtcdKeys.Sessions);

        Assert.True(name.Length < 2048);
    }

    [Fact]
    public void ForKey_RangeOfAKey_HoldsItsChildrenOnly()
    {
        var keys = CreateKeys();
        var a = Keyspace.CreateKey("a");
        var start = keys.ForKey(a, EtcdKeys.Records);
        var end = EtcdKeys.RangeEnd(start);

        var child = keys.ForKey(Keyspace.CreateKey("a", "b"), EtcdKeys.Records);
        var sibling = keys.ForKey(Keyspace.CreateKey("ab"), EtcdKeys.Records);
        var otherPrimitive = keys.ForKey(a, EtcdKeys.Counters);

        Assert.True(InRange(start, end, child));
        Assert.False(InRange(start, end, sibling));
        Assert.False(InRange(start, end, otherPrimitive));
    }

    #endregion

    #region ForProbe Tests

    [Fact]
    public void ForProbe_HexToken_IsPrefixProbeAndToken()
    {
        var keys = CreateKeys();

        var name = keys.ForProbe("0af");

        Assert.Equal("p/_probe/0af/", Text(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0AF")]
    [InlineData("xyz")]
    public void ForProbe_InvalidToken_Throws(string token)
    {
        var keys = CreateKeys();

        Assert.Throws<ArgumentException>(() => keys.ForProbe(token));
    }

    #endregion

    #region RangeEnd Tests

    [Fact]
    public void RangeEnd_LastByteBelowMax_RaisesIt()
    {
        var end = EtcdKeys.RangeEnd([0x61, 0x2F]);

        Assert.Equal([0x61, 0x30], end);
    }

    [Fact]
    public void RangeEnd_TrailingMaxBytes_DropsThemAndRaisesThePreviousByte()
    {
        var end = EtcdKeys.RangeEnd([0x61, 0xFF, 0xFF]);

        Assert.Equal([0x62], end);
    }

    [Fact]
    public void RangeEnd_AllMaxBytes_IsSingleZero()
    {
        var end = EtcdKeys.RangeEnd([0xFF, 0xFF]);

        Assert.Equal([0x00], end);
    }

    #endregion
}
