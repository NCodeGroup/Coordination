// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace NCode.Coordination.Tests;

public sealed class CoordinationKeyPropertyTests
{
    private const string ReplaySeed = "1594,1597";

    private static readonly Keyspace ProdKeyspace = new("prod", "cell-1");

    private static readonly Gen<KeySegment> TextSegmentGen = Gen.Elements(
            "a",
            "b",
            "refresh",
            "x-1"
        )
        .Select(KeySegment.FromString);

    private static readonly Gen<KeySegment> NumberSegmentGen = Gen.Choose(0, 1000)
        .Select(value => KeySegment.FromInt64(value));

    private static readonly Gen<KeySegment> SegmentGen = Gen.OneOf(
        TextSegmentGen,
        NumberSegmentGen
    );

    private static readonly Gen<KeySegment[]> SegmentsGen = Gen.Choose(
            1,
            CoordinationKey.MaxSegments
        )
        .SelectMany(count => Gen.ArrayOf(SegmentGen, count));

    private static readonly Arbitrary<KeySegment[]> SegmentsArbitrary = SegmentsGen.ToArbitrary();

    [Property(Replay = ReplaySeed)]
    public Property IsPrefixOf_WhenTheOtherKeyExtendsThisKey_IsTrue() =>
        Prop.ForAll(SegmentsArbitrary, segments =>
        {
            var key = new CoordinationKey(ProdKeyspace, segments);
            var prefixLength = Math.Max(1, segments.Length / 2);
            var prefix = new CoordinationKey(ProdKeyspace, segments[..prefixLength]);

            return prefix.IsPrefixOf(key) && key.IsPrefixOf(key);
        });

    [Property(Replay = ReplaySeed)]
    public Property Equals_WhenKeysShareSegments_AgreesWithGetHashCode() =>
        Prop.ForAll(SegmentsArbitrary, segments =>
        {
            var first = new CoordinationKey(ProdKeyspace, segments);
            var second = new CoordinationKey(ProdKeyspace, segments);

            return first.Equals(second) && first.GetHashCode() == second.GetHashCode();
        });
}
