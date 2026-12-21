// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace NCode.Coordination.Etcd.Keys.Tests;

public sealed class EtcdKeysTests
{
    private const string Prefix = "p/";

    private const string RecordsStart = "p/prod/ttcell/n7/_r/";

    private static Keyspace Keyspace { get; } = new("prod", "tcell", 7);

    private static EtcdKeys CreateKeys() => new(Prefix);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static bool InRange(byte[] start, byte[] end, byte[] candidate) =>
        candidate.AsSpan().SequenceCompareTo(start) >= 0
        && candidate.AsSpan().SequenceCompareTo(end) < 0;

    /// <summary>
    /// Returns the encoding of one segment, as the name of a record key that holds only that segment ends.
    /// </summary>
    private static string EncodedSegment(KeySegment segment)
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey(segment);
        var name = keys.ForKey(key, EtcdKeys.Records);
        var text = Text(name);

        Assert.StartsWith(RecordsStart, text, StringComparison.Ordinal);
        Assert.EndsWith("/", text, StringComparison.Ordinal);
        return text[RecordsStart.Length..^1];
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullPrefix_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new EtcdKeys(null!));

        Assert.Equal("prefix", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("p")]
    [InlineData("a b/")]
    [InlineData("p~/")]
    public void Constructor_InvalidPrefix_Throws(string prefix)
    {
        var exception = Assert.Throws<ArgumentException>(() => new EtcdKeys(prefix));

        Assert.Equal("prefix", exception.ParamName);
        Assert.StartsWith(EtcdKeys.PrefixMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_PrefixOf129Characters_Throws()
    {
        var prefix = new string('p', 128) + "/";

        var exception = Assert.Throws<ArgumentException>(() => new EtcdKeys(prefix));

        Assert.Equal("prefix", exception.ParamName);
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
        var isValid = EtcdKeys.IsValidPrefix(EtcdKeys.DefaultPrefix);

        Assert.True(isValid);
    }

    #endregion

    #region PrefixMessage Property Tests

    [Fact]
    public void PrefixMessage_Always_NamesTheLongestPrefix()
    {
        var message = EtcdKeys.PrefixMessage;

        Assert.Equal(
            "A key prefix is 1 to 128 letters, digits, '-', '_', '.' and '/', ending in '/'.",
            message
        );
    }

    #endregion

    #region IsValidPrefix Tests

    [Fact]
    public void IsValidPrefix_Null_ReturnsFalse()
    {
        var isValid = EtcdKeys.IsValidPrefix(null);

        Assert.False(isValid);
    }

    [Fact]
    public void IsValidPrefix_TrailingNewline_ReturnsFalse()
    {
        var isValid = EtcdKeys.IsValidPrefix("p/\n");

        Assert.False(isValid);
    }

    #endregion

    #region ForKeyspace Tests

    [Fact]
    public void ForKeyspace_Keyspace_IsPrefixClusterAndSegments()
    {
        var keys = CreateKeys();

        var name = keys.ForKeyspace(Keyspace);

        var text = Text(name);

        Assert.Equal("p/prod/ttcell/n7/", text);
    }

    [Fact]
    public void ForKeyspace_NullKeyspace_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() => keys.ForKeyspace(null!));

        Assert.Equal("keyspace", exception.ParamName);
    }

    #endregion

    #region ForPrimitive Tests

    [Fact]
    public void ForPrimitive_Tag_AddsTheTag()
    {
        var keys = CreateKeys();

        var name = keys.ForPrimitive(Keyspace, EtcdKeys.Records);

        var text = Text(name);

        Assert.Equal("p/prod/ttcell/n7/_r/", text);
    }

    [Fact]
    public void ForPrimitive_InvalidTag_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentException>(() => keys.ForPrimitive(Keyspace, "r"));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForPrimitive_NullKeyspace_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForPrimitive(null!, EtcdKeys.Records)
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    [Fact]
    public void ForPrimitive_NullTag_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForPrimitive(Keyspace, null!)
        );

        Assert.Equal("tag", exception.ParamName);
    }

    #endregion

    #region ForKey Tests

    [Fact]
    public void ForKey_TextWithReservedCharacters_EscapesEachUtf8Byte()
    {
        var segment = KeySegment.FromString("aZ9-._ /~\u00e9");

        var encoded = EncodedSegment(segment);

        Assert.Equal("taZ9-._~20~2F~7E~C3~A9", encoded);
    }

    [Fact]
    public void ForKey_Text64Characters_StaysText()
    {
        var text = new string('a', 64);
        var segment = KeySegment.FromString(text);

        var encoded = EncodedSegment(segment);

        Assert.Equal("t" + text, encoded);
    }

    [Fact]
    public void ForKey_Text65Characters_IsItsDigest()
    {
        var text = new string('a', 65);
        var segment = KeySegment.FromString(text);

        var encoded = EncodedSegment(segment);

        Assert.Equal("hY1NhxIu56rFBmOduqKt_GkFoXWrWKqkUbTAdTxfrCuA", encoded);
    }

    [Fact]
    public void ForKey_EscapedTextOver64Characters_IsItsDigest()
    {
        var text = new string('\u20ac', 8);
        var segment = KeySegment.FromString(text);

        var encoded = EncodedSegment(segment);

        // Python's base64.urlsafe_b64encode(hashlib.sha256(("\u20ac" * 8).encode()).digest()), without its "=".
        Assert.Equal("ha3CFaTLz4gIs-UFySnI3SUr0iyQHpmJSUHTeMz2CkUY", encoded);
    }

    [Fact]
    public void ForKey_Number_IsNAndTheDecimal()
    {
        var segment = KeySegment.FromInt64(-42);

        var encoded = EncodedSegment(segment);

        Assert.Equal("n-42", encoded);
    }

    [Fact]
    public void ForKey_LeastNumber_IsNAndTheDecimal()
    {
        var segment = KeySegment.FromInt64(long.MinValue);

        var encoded = EncodedSegment(segment);

        Assert.Equal("n-9223372036854775808", encoded);
    }

    [Fact]
    public void ForKey_Uuid_IsUAndThirtyTwoHexDigits()
    {
        var guid = Guid.Parse("0A1B2C3D-4E5F-6071-8293-A4B5C6D7E8F9");
        var segment = KeySegment.FromGuid(guid);

        var encoded = EncodedSegment(segment);

        Assert.Equal("u0a1b2c3d4e5f60718293a4b5c6d7e8f9", encoded);
    }

    [Fact]
    public void ForKey_Key_AddsEachSegment()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("a", 2L);

        var name = keys.ForKey(key, EtcdKeys.Records);

        var text = Text(name);

        Assert.Equal("p/prod/ttcell/n7/_r/ta/n2/", text);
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
    public void ForKey_NullKey_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForKey(null!, EtcdKeys.Records)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForKey_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("a");

        var exception = Assert.Throws<ArgumentNullException>(() => keys.ForKey(key, null!));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForKey_PartitionDepths_NameDifferentKeys()
    {
        var keys = CreateKeys();
        var unpartitioned = Keyspace.CreateKey("a", "b");
        var partitioned = unpartitioned with { PartitionDepth = 1 };

        var firstName = keys.ForKey(unpartitioned, EtcdKeys.Occurrences);
        var secondName = keys.ForKey(partitioned, EtcdKeys.Occurrences);

        var first = Text(firstName);
        var second = Text(secondName);

        Assert.True(
            first != second,
            "Keys that differ only in their partition depth share an etcd key."
        );
        Assert.Equal("p/prod/ttcell/n7/_o/ta/tb/p1/", second);
    }

    [Fact]
    public void ForKey_RangeOfAKey_HoldsItsChildrenOnly()
    {
        var keys = CreateKeys();
        var a = Keyspace.CreateKey("a");
        var start = keys.ForKey(a, EtcdKeys.Records);
        var end = EtcdKeys.RangeEnd(start);

        var childKey = Keyspace.CreateKey("a", "b");
        var child = keys.ForKey(childKey, EtcdKeys.Records);
        var siblingKey = Keyspace.CreateKey("ab");
        var sibling = keys.ForKey(siblingKey, EtcdKeys.Records);
        var otherPrimitive = keys.ForKey(a, EtcdKeys.Counters);

        var childInRange = InRange(start, end, child);
        var siblingInRange = InRange(start, end, sibling);
        var otherPrimitiveInRange = InRange(start, end, otherPrimitive);

        Assert.True(childInRange);
        Assert.False(siblingInRange);
        Assert.False(otherPrimitiveInRange);
    }

    #endregion

    #region ForOwnKeys Tests

    [Fact]
    public void ForOwnKeys_Key_AddsTheMark()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var name = keys.ForOwnKeys(key, EtcdKeys.Sets);

        var text = Text(name);

        Assert.Equal("p/prod/ttcell/n7/_s/tset/_", text);
    }

    [Fact]
    public void ForOwnKeys_RangeOfAKey_HoldsItsOwnKeysOnly()
    {
        var keys = CreateKeys();
        var set = Keyspace.CreateKey("set");
        var start = keys.ForOwnKeys(set, EtcdKeys.Sets);
        var end = EtcdKeys.RangeEnd(start);
        var member = KeySegment.FromString("m");
        var longer = Keyspace.CreateKey("set", "x");
        var partitioned = set with { PartitionDepth = 1 };

        var own = keys.ForOwnKey(set, EtcdKeys.Sets, member);
        var longerKey = keys.ForOwnKey(longer, EtcdKeys.Sets, member);
        var partitionedTwin = keys.ForOwnKey(partitioned, EtcdKeys.Sets, member);

        var ownInRange = InRange(start, end, own);
        var longerKeyInRange = InRange(start, end, longerKey);
        var partitionedTwinInRange = InRange(start, end, partitionedTwin);

        Assert.True(ownInRange);
        Assert.False(longerKeyInRange);
        Assert.False(partitionedTwinInRange);
    }

    [Fact]
    public void ForOwnKeys_NullKey_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKeys(null!, EtcdKeys.Sets)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForOwnKeys_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentException>(() => keys.ForOwnKeys(key, "s"));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForOwnKeys_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentNullException>(() => keys.ForOwnKeys(key, null!));

        Assert.Equal("tag", exception.ParamName);
    }

    #endregion

    #region ForOwnKey Tests

    [Fact]
    public void ForOwnKey_Segment_AddsTheMarkAndTheSegment()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m1");

        var name = keys.ForOwnKey(key, EtcdKeys.Sets, member);

        var text = Text(name);

        Assert.Equal("p/prod/ttcell/n7/_s/tset/_tm1/", text);
    }

    [Fact]
    public void ForOwnKey_NullSegment_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKey(key, EtcdKeys.Sets, null!)
        );

        Assert.Equal("segment", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_NullKey_Throws()
    {
        var keys = CreateKeys();
        var member = KeySegment.FromString("m");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKey(null!, EtcdKeys.Sets, member)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m");

        var exception = Assert.Throws<ArgumentException>(() => keys.ForOwnKey(key, "s", member));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKey(key, null!, member)
        );

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_LongestKeyAndMember_IsUnder2048Bytes()
    {
        var prefix = new string('p', 127) + "/";
        var keys = new EtcdKeys(prefix);
        var long256 = new string('\u20ac', 256);
        var keyspaceSegments = Enumerable
            .Range(0, Keyspace.MaxSegments)
            .Select(_ => KeySegment.FromString(long256));
        var keySegments = Enumerable
            .Range(0, CoordinationKey.MaxSegments)
            .Select(_ => KeySegment.FromString(long256))
            .ToArray();
        var cluster = new string('c', Keyspace.MaxClusterLength);
        var keyspace = new Keyspace(cluster, keyspaceSegments);
        var key = keyspace.CreateKey(keySegments) with
        {
            PartitionDepth = CoordinationKey.MaxSegments,
        };

        var member = KeySegment.FromString(long256);

        var name = keys.ForOwnKey(key, EtcdKeys.Sets, member);

        Assert.True(name.Length < 2048);
    }

    #endregion

    #region ForProbe Tests

    [Fact]
    public void ForProbe_HexToken_IsPrefixProbeAndToken()
    {
        var keys = CreateKeys();

        var name = keys.ForProbe("0af");

        var text = Text(name);

        Assert.Equal("p/_probe/0af/", text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0AF")]
    [InlineData("xyz")]
    public void ForProbe_InvalidToken_Throws(string token)
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentException>(() => keys.ForProbe(token));

        Assert.Equal("token", exception.ParamName);
    }

    #endregion

    #region ForSession Tests

    [Fact]
    public void ForSession_SessionId_IsKeyspaceSessionsTagAndId()
    {
        var keys = CreateKeys();

        var name = keys.ForSession(Keyspace, "00000000000000ab");

        var text = Text(name);

        Assert.Equal("p/prod/ttcell/n7/_a/00000000000000ab/", text);
    }

    [Fact]
    public void ForSession_NullKeyspace_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForSession(null!, "00000000000000ab")
        );

        Assert.Equal("keyspace", exception.ParamName);
    }

    [Fact]
    public void ForSession_NullId_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForSession(Keyspace, null!)
        );

        Assert.Equal("id", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("00000000000000AB")]
    [InlineData("0000000000000ab")]
    [InlineData("000000000000000ab")]
    [InlineData("session-1")]
    public void ForSession_InvalidId_Throws(string id)
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentException>(() => keys.ForSession(Keyspace, id));

        Assert.Equal("id", exception.ParamName);
    }

    #endregion

    #region IsSessionId Tests

    [Theory]
    [InlineData("00000000000000ab", true)]
    [InlineData("0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF", false)]
    [InlineData("0123456789abcde", false)]
    [InlineData("0123456789abcdefa", false)]
    [InlineData("0123456789abcdeg", false)]
    [InlineData(null, false)]
    public void IsSessionId_Text_IsTrueForSixteenLowercaseHexDigits(string? id, bool expected)
    {
        var actual = EtcdKeys.IsSessionId(id);

        Assert.Equal(expected, actual);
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

    #region PartitionDepthOf Tests

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void PartitionDepthOf_TheNameOfAKey_IsItsDepth(int depth)
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("p1", "a", 2) with { PartitionDepth = depth };
        var name = keys.ForKey(key, EtcdKeys.Records);

        var actual = EtcdKeys.PartitionDepthOf(name);

        Assert.Equal(depth, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("p/prod/_r/ta")]
    public void PartitionDepthOf_ANameWithoutADepth_IsZero(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);

        var actual = EtcdKeys.PartitionDepthOf(bytes);

        Assert.Equal(0, actual);
    }

    [Theory]
    [InlineData("p/prod/_r/ta/p/")]
    [InlineData("p/prod/_r/ta/p0/")]
    [InlineData("p/prod/_r/ta/p01/")]
    [InlineData("p/prod/_r/ta/p-1/")]
    [InlineData("p/prod/_r/ta/p+1/")]
    [InlineData("p/prod/_r/ta/p1x/")]
    [InlineData("p/prod/_r/ta/p99999999999/")]
    public void PartitionDepthOf_ALastPartThatIsNotADepth_ThrowsFormatException(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);

        var exception = Assert.Throws<FormatException>(() => EtcdKeys.PartitionDepthOf(bytes));

        Assert.Equal(EtcdKeys.DepthMessage, exception.Message);
    }

    #endregion
}
