// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// The Consul images the provider's tests run against, one per release.
/// </summary>
internal static class ConsulImages
{
    /// <summary>
    /// The 2.1 release the tests run against.
    /// </summary>
    public const string Release21 = "2.1.1";

    /// <summary>
    /// The 2.0 release the tests run against.
    /// </summary>
    public const string Release20 = "2.0.4";

    /// <summary>
    /// The Consul 2.1.1 image, pinned by its tag and the digest of its multi-architecture index.
    /// </summary>
    public const string Image21 =
        "hashicorp/consul:2.1.1@sha256:a88c5e1c766c8060c70310127b045ab9073b97e7bbeb81da63906c8e23738e04";

    /// <summary>
    /// The Consul 2.0.4 image, pinned by its tag and the digest of its multi-architecture index.
    /// </summary>
    public const string Image20 =
        "hashicorp/consul:2.0.4@sha256:1c59f007df8ea1c21b2558dc73ef8d99047bc895d9e52e635d1e745e35fe9a54";

    /// <summary>
    /// Gets the image of a release.
    /// </summary>
    /// <param name="release">The release, <see cref="Release21"/> or <see cref="Release20"/>.</param>
    /// <returns>The image of the release.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The release is neither of the two.</exception>
    public static string Of(string release) =>
        release switch
        {
            Release21 => Image21,
            Release20 => Image20,
            _ => throw new ArgumentOutOfRangeException(
                nameof(release),
                release,
                "The release is not one the tests run against."
            ),
        };
}
