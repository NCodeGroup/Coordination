// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace NCode.Coordination.Consul.Keys.Tests;

public sealed class ConsulKeysTests
{
    private const string Prefix = "p/";

    private const string RecordsStart = "p/prod/ttcell/n7/_r/";

    private const string KeyspacePath = "p/prod/ttcell/n7/";

    private const string CapacityName = "capacity";

    private const string SessionId = "0ddbea7d-4e4a-8513-5874-b4f82890d678";

    private const string NameMessage =
        "A name in a key path is 1 or more lowercase letters, digits and '-'.";

    private static Keyspace Keyspace { get; } = new("prod", "tcell", 7L);

    private static ConsulKeys CreateKeys() => new(Prefix);

    /// <summary>
    /// Returns the encoding of one segment, as the path of a record key that holds only that segment ends.
    /// </summary>
    private static string EncodedSegment(KeySegment segment)
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey(segment);
        var path = keys.ForKey(key, ConsulKeys.Records);

        Assert.StartsWith(RecordsStart, path, StringComparison.Ordinal);
        Assert.EndsWith("/", path, StringComparison.Ordinal);
        return path[RecordsStart.Length..^1];
    }

    #region Constructor Tests

    [Fact]
    public void Constructor_NullPrefix_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new ConsulKeys(null!));

        Assert.Equal("prefix", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("p")]
    [InlineData("/p/")]
    [InlineData("a//")]
    [InlineData("./")]
    [InlineData("a/../")]
    [InlineData("a b/")]
    public void Constructor_InvalidPrefix_Throws(string prefix)
    {
        var exception = Assert.Throws<ArgumentException>(() => new ConsulKeys(prefix));

        Assert.Equal("prefix", exception.ParamName);
        Assert.StartsWith(ConsulKeys.PrefixMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_PrefixOf129Characters_Throws()
    {
        var prefix = new string('p', 128) + "/";

        var exception = Assert.Throws<ArgumentException>(() => new ConsulKeys(prefix));

        Assert.Equal("prefix", exception.ParamName);
    }

    [Fact]
    public void Constructor_PrefixOf128Characters_IsKept()
    {
        var prefix = new string('p', 127) + "/";

        var keys = new ConsulKeys(prefix);

        Assert.Equal(prefix, keys.Prefix);
    }

    [Theory]
    [InlineData("p/")]
    [InlineData("..a/")]
    public void Constructor_ValidPrefix_IsKept(string prefix)
    {
        var keys = new ConsulKeys(prefix);

        Assert.Equal(prefix, keys.Prefix);
    }

    #endregion

    #region DefaultPrefix Property Tests

    [Fact]
    public void DefaultPrefix_Always_IsValid()
    {
        var isValid = ConsulKeys.IsValidPrefix(ConsulKeys.DefaultPrefix);

        Assert.True(isValid);
    }

    #endregion

    #region PrefixMessage Property Tests

    [Fact]
    public void PrefixMessage_Always_NamesTheLongestPrefix()
    {
        var message = ConsulKeys.PrefixMessage;

        Assert.Equal(
            "A key prefix is up to 128 letters, digits, '-', '_', '.' and '/', in parts that each end in '/' and are neither empty, '.' nor '..'.",
            message
        );
    }

    #endregion

    #region IsValidPrefix Tests

    [Fact]
    public void IsValidPrefix_Null_ReturnsFalse()
    {
        var isValid = ConsulKeys.IsValidPrefix(null);

        Assert.False(isValid);
    }

    [Fact]
    public void IsValidPrefix_TrailingNewline_ReturnsFalse()
    {
        var isValid = ConsulKeys.IsValidPrefix("p/\n");

        Assert.False(isValid);
    }

    #endregion

    #region ForKeyspace Tests

    [Fact]
    public void ForKeyspace_Keyspace_IsPrefixClusterAndSegments()
    {
        var keys = CreateKeys();

        var path = keys.ForKeyspace(Keyspace);

        Assert.Equal(KeyspacePath, path);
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

        var path = keys.ForPrimitive(Keyspace, ConsulKeys.Records);

        Assert.Equal(RecordsStart, path);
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
            keys.ForPrimitive(null!, ConsulKeys.Records)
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

        // "h" and Python's base64.urlsafe_b64encode(hashlib.sha256(("a" * 65).encode()).digest()), without its "=".
        Assert.Equal("hY1NhxIu56rFBmOduqKt_GkFoXWrWKqkUbTAdTxfrCuA", encoded);
    }

    [Fact]
    public void ForKey_Number_IsNAndTheDecimal()
    {
        var segment = KeySegment.FromInt64(-42L);

        var encoded = EncodedSegment(segment);

        Assert.Equal("n-42", encoded);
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

        var path = keys.ForKey(key, ConsulKeys.Records);

        Assert.Equal("p/prod/ttcell/n7/_r/ta/n2/", path);
    }

    [Fact]
    public void ForKey_PartitionDepth_AddsItsPart()
    {
        var keys = CreateKeys();
        var unpartitioned = Keyspace.CreateKey("a", "b");
        var partitioned = unpartitioned with { PartitionDepth = 1 };

        var first = keys.ForKey(unpartitioned, ConsulKeys.Records);
        var second = keys.ForKey(partitioned, ConsulKeys.Records);

        Assert.NotEqual(first, second);
        Assert.Equal("p/prod/ttcell/n7/_r/ta/tb/p1/", second);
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
            keys.ForKey(null!, ConsulKeys.Records)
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
    public void ForKey_LongestKey_IsUnder2048Bytes()
    {
        var prefix = new string('p', 127) + "/";
        var keys = new ConsulKeys(prefix);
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

        var path = keys.ForKey(key, ConsulKeys.Sets);

        var bytes = Encoding.UTF8.GetByteCount(path);
        Assert.True(bytes < 2048);
    }

    #endregion

    #region ForOwnKeys Tests

    [Fact]
    public void ForOwnKeys_Key_AddsTheMark()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var path = keys.ForOwnKeys(key, ConsulKeys.Sets);

        Assert.Equal("p/prod/ttcell/n7/_s/tset/_", path);
    }

    [Fact]
    public void ForOwnKeys_NullKey_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKeys(null!, ConsulKeys.Sets)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForOwnKeys_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentNullException>(() => keys.ForOwnKeys(key, null!));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForOwnKeys_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentException>(() => keys.ForOwnKeys(key, "s"));

        Assert.Equal("tag", exception.ParamName);
    }

    #endregion

    #region ForOwnKey Tests

    [Fact]
    public void ForOwnKey_Name_AddsTheMarkTheNameAndASlash()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("sem");

        var path = keys.ForOwnKey(key, ConsulKeys.Semaphores, CapacityName);

        Assert.Equal("p/prod/ttcell/n7/_m/tsem/_capacity/", path);
    }

    [Fact]
    public void ForOwnKey_NullKey_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKey(null!, ConsulKeys.Semaphores, CapacityName)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("sem");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKey(key, null!, CapacityName)
        );

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("sem");

        var exception = Assert.Throws<ArgumentException>(() =>
            keys.ForOwnKey(key, "m", CapacityName)
        );

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForOwnKey_NullName_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("sem");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForOwnKey(key, ConsulKeys.Semaphores, null!)
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Capacity")]
    [InlineData("a/b")]
    public void ForOwnKey_InvalidName_ThrowsForTheName(string name)
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("sem");

        var exception = Assert.Throws<ArgumentException>(() =>
            keys.ForOwnKey(key, ConsulKeys.Semaphores, name)
        );

        Assert.Equal("name", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Capacity")]
    [InlineData("a/b")]
    public void ForOwnKey_InvalidName_ThrowsTheNameMessage(string name)
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("sem");

        var exception = Assert.Throws<ArgumentException>(() =>
            keys.ForOwnKey(key, ConsulKeys.Semaphores, name)
        );

        Assert.StartsWith(NameMessage, exception.Message, StringComparison.Ordinal);
    }

    #endregion

    #region ForSession Tests

    [Fact]
    public void ForSession_Id_IsTheStartOfTheSessionsTheIdAndASlash()
    {
        var keys = CreateKeys();

        var path = keys.ForSession(Keyspace, SessionId);

        var expected = $"p/prod/ttcell/n7/_a/{SessionId}/";
        Assert.Equal(expected, path);
    }

    [Fact]
    public void ForSession_NullKeyspace_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForSession(null!, SessionId)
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
    [InlineData("0DDBEA7D")]
    [InlineData("a/b")]
    public void ForSession_InvalidId_ThrowsForTheId(string id)
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentException>(() => keys.ForSession(Keyspace, id));

        Assert.Equal("id", exception.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0DDBEA7D")]
    [InlineData("a/b")]
    public void ForSession_InvalidId_ThrowsTheNameMessage(string id)
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentException>(() => keys.ForSession(Keyspace, id));

        Assert.StartsWith(NameMessage, exception.Message, StringComparison.Ordinal);
    }

    #endregion

    #region ForMembers Tests

    [Fact]
    public void ForMembers_Key_AddsTheMarkAndASlash()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var path = keys.ForMembers(key, ConsulKeys.Sets);

        Assert.Equal("p/prod/ttcell/n7/_s/tset/_/", path);
    }

    [Fact]
    public void ForMembers_NullKey_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForMembers(null!, ConsulKeys.Sets)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForMembers_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentNullException>(() => keys.ForMembers(key, null!));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForMembers_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentException>(() => keys.ForMembers(key, "s"));

        Assert.Equal("tag", exception.ParamName);
    }

    #endregion

    #region ForMember Tests

    [Fact]
    public void ForMember_Member_AddsTheEncodedMember()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m1");

        var path = keys.ForMember(key, ConsulKeys.Sets, member);

        Assert.Equal("p/prod/ttcell/n7/_s/tset/_/tm1/", path);
    }

    [Fact]
    public void ForMember_Member_StaysOutOfTheRangeOfAKeyBelowTheSet()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var below = Keyspace.CreateKey("set", "x");
        var member = KeySegment.FromString("m1");

        var path = keys.ForMember(key, ConsulKeys.Sets, member);

        var belowPath = keys.ForKey(below, ConsulKeys.Sets);
        var inRange = path.StartsWith(belowPath, StringComparison.Ordinal);
        Assert.False(inRange);
    }

    [Fact]
    public void ForMember_NullKey_Throws()
    {
        var keys = CreateKeys();
        var member = KeySegment.FromString("m1");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForMember(null!, ConsulKeys.Sets, member)
        );

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void ForMember_NullTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m1");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForMember(key, null!, member)
        );

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForMember_InvalidTag_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");
        var member = KeySegment.FromString("m1");

        var exception = Assert.Throws<ArgumentException>(() => keys.ForMember(key, "s", member));

        Assert.Equal("tag", exception.ParamName);
    }

    [Fact]
    public void ForMember_NullMember_Throws()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set");

        var exception = Assert.Throws<ArgumentNullException>(() =>
            keys.ForMember(key, ConsulKeys.Sets, null!)
        );

        Assert.Equal("member", exception.ParamName);
    }

    #endregion

    #region SetOfMember Tests

    [Fact]
    public void SetOfMember_PathOfAMember_IsThePathOfItsSet()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set", "a_");
        var member = KeySegment.FromString("m1");
        var memberPath = keys.ForMember(key, ConsulKeys.Sets, member);

        var setPath = ConsulKeys.SetOfMember(KeyspacePath, memberPath);

        var expected = keys.ForKey(key, ConsulKeys.Sets);
        Assert.Equal(expected, setPath);
    }

    [Fact]
    public void SetOfMember_PathOfAMemberOfAPartitionedSet_IsThePathOfItsSet()
    {
        var keys = CreateKeys();
        var key = Keyspace.CreateKey("set", "a") with { PartitionDepth = 1 };
        var member = KeySegment.FromInt64(5);
        var memberPath = keys.ForMember(key, ConsulKeys.Sets, member);

        var setPath = ConsulKeys.SetOfMember(KeyspacePath, memberPath);

        var expected = keys.ForKey(key, ConsulKeys.Sets);
        Assert.Equal(expected, setPath);
    }

    [Theory]
    [InlineData("p/prod/ttcell/n7/_s/tset/")]
    [InlineData("p/prod/ttcell/n7/_s/tset/_/")]
    [InlineData("p/prod/ttcell/n7/_s/_/tm1/")]
    [InlineData("p/prod/ttcell/n7/_s/tab_/tm1/")]
    [InlineData("p/prod/ttcell/n7/_s/tset/_/tm1")]
    [InlineData("p/prod/ttcell/n7/_r/tset/_/tm1/")]
    [InlineData("p/prod/ttcell/n8/_s/tset/_/tm1/")]
    public void SetOfMember_PathOfNoMember_IsNull(string path)
    {
        var setPath = ConsulKeys.SetOfMember(KeyspacePath, path);

        Assert.Null(setPath);
    }

    [Fact]
    public void SetOfMember_NullKeyspacePath_Throws()
    {
        const string memberPath = "p/prod/ttcell/n7/_s/tset/_/tm1/";

        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulKeys.SetOfMember(null!, memberPath)
        );

        Assert.Equal("keyspacePath", exception.ParamName);
    }

    [Fact]
    public void SetOfMember_NullMemberPath_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulKeys.SetOfMember(KeyspacePath, null!)
        );

        Assert.Equal("memberPath", exception.ParamName);
    }

    #endregion

    #region ForProbe Tests

    [Fact]
    public void ForProbe_HexToken_IsPrefixProbeAndToken()
    {
        var keys = CreateKeys();

        var path = keys.ForProbe("0af");

        Assert.Equal("p/_probe/0af/", path);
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

    [Fact]
    public void ForProbe_NullToken_Throws()
    {
        var keys = CreateKeys();

        var exception = Assert.Throws<ArgumentNullException>(() => keys.ForProbe(null!));

        Assert.Equal("token", exception.ParamName);
    }

    #endregion

    #region ExpiryRegistry Property Tests

    [Fact]
    public void ExpiryRegistry_Always_IsPrefixAndTheExpiryTag()
    {
        var keys = CreateKeys();

        var registry = keys.ExpiryRegistry;

        Assert.Equal("p/_x/", registry);
    }

    #endregion

    #region ForRegistration Tests

    [Fact]
    public void ForRegistration_KeyspacePath_IsRegistryAndDigest()
    {
        var keys = CreateKeys();

        var path = keys.ForRegistration(KeyspacePath);

        // The digest is Python's base64.urlsafe_b64encode(hashlib.sha256(b"p/prod/ttcell/n7/").digest()),
        // without its "=".
        Assert.Equal("p/_x/X6JDFypXnN5ryV9YWpv6x8A7DEW0BzY-HsAkkf5CP9Q/", path);
    }

    #endregion

    #region ForExpiryBuckets Tests

    [Fact]
    public void ForExpiryBuckets_KeyspacePath_AddsTheExpiryTag()
    {
        var path = ConsulKeys.ForExpiryBuckets(KeyspacePath);

        Assert.Equal("p/prod/ttcell/n7/_x/", path);
    }

    [Fact]
    public void ForExpiryBuckets_NullKeyspacePath_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulKeys.ForExpiryBuckets(null!)
        );

        Assert.Equal("keyspacePath", exception.ParamName);
    }

    #endregion

    #region ForExpiryBucket Tests

    [Fact]
    public void ForExpiryBucket_Bucket_AddsTheBucket()
    {
        var path = ConsulKeys.ForExpiryBucket(KeyspacePath, 1767225610L);

        Assert.Equal("p/prod/ttcell/n7/_x/1767225610/", path);
    }

    #endregion

    #region ForExpiryEntry Tests

    [Fact]
    public void ForExpiryEntry_KeyPath_AddsTheDigestOfTheKeyPath()
    {
        var path = ConsulKeys.ForExpiryEntry(
            KeyspacePath,
            1767225610L,
            "p/prod/ttcell/n7/_r/ta/n2/"
        );

        // The digest is Python's base64.urlsafe_b64encode(hashlib.sha256(b"p/prod/ttcell/n7/_r/ta/n2/").digest()),
        // without its "=".
        Assert.Equal(
            "p/prod/ttcell/n7/_x/1767225610/e-6-6utYht9kH-dAflLbRnjN1yAxgy98wysJozFy8aA/",
            path
        );
    }

    #endregion

    #region Digest Tests

    [Fact]
    public void Digest_NullPath_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulKeys.Digest(null!));

        Assert.Equal("path", exception.ParamName);
    }

    [Theory]
    [InlineData(256, "AtcWDXfhjGRHvoDC41XH7UOIVFJxcCxQJTsJFMZc5f4")]
    [InlineData(257, "6NlcwrS8GYxUtAvSFN-Vivtl9ec9LC6v4Fk89cY1wfA")]
    [InlineData(1_000, "Qe3s5C1j6Nm_UVqbppMuHCDLyfWl0TRkWttdsblzfqM")]
    public void Digest_PathAtAndPastTheStackBuffer_IsItsDigest(int length, string expected)
    {
        var path = new string('a', length);

        var digest = ConsulKeys.Digest(path);

        // Python's base64.urlsafe_b64encode(hashlib.sha256(b"a" * length).digest()), without its "=". A path of 256
        // bytes is the longest that the digest encodes on the stack, and one of 257 the shortest it rents an array for.
        Assert.Equal(expected, digest);
    }

    [Fact]
    public void Digest_MultiByteCharactersPastTheStackBuffer_IsItsDigest()
    {
        var path = new string('\u00e9', 200);

        var digest = ConsulKeys.Digest(path);

        // 200 characters of 2 bytes each are 400 bytes, past the stack buffer's 256, though they are fewer than 256
        // characters. Python's base64.urlsafe_b64encode(hashlib.sha256(("\u00e9" * 200).encode()).digest()), without
        // its "=".
        Assert.Equal("3yCyqmJi6Z4TOqfzYUvnB9NcQVXRfiqny7SdpVWkVMM", digest);
    }

    #endregion

    #region EncodeSegment Tests

    [Fact]
    public void EncodeSegment_NullSegment_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulKeys.EncodeSegment(null!));

        Assert.Equal("segment", exception.ParamName);
    }

    #endregion
}
