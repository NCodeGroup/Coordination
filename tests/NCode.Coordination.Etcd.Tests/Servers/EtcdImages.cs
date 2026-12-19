// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// The etcd images the provider's tests run against, one per release.
/// </summary>
internal static class EtcdImages
{
    /// <summary>
    /// The 3.7 release the tests run against.
    /// </summary>
    public const string Release37 = "3.7.4";

    /// <summary>
    /// The 3.5 release the tests run against.
    /// </summary>
    public const string Release35 = "3.5.36";

    /// <summary>
    /// The etcd 3.7.4 image, pinned by its tag and the digest of its multi-architecture index.
    /// </summary>
    public const string Image37 =
        "quay.io/coreos/etcd:v3.7.4@sha256:641c8cb2492aedf4c693b20029a56f325f9b18754bb7dc9f6eac22c99786228c";

    /// <summary>
    /// The etcd 3.5.36 image, pinned by its tag and the digest of its multi-architecture index.
    /// </summary>
    public const string Image35 =
        "quay.io/coreos/etcd:v3.5.36@sha256:f3c241cc04cc5bf88c5ded7a6d8dbab12de3783bbe0f699ece745feb5ad8e336";

    /// <summary>
    /// Gets the image of a release.
    /// </summary>
    /// <param name="release">The release, <see cref="Release37"/> or <see cref="Release35"/>.</param>
    /// <returns>The image of the release.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The release is neither of the two.</exception>
    public static string Of(string release) =>
        release switch
        {
            Release37 => Image37,
            Release35 => Image35,
            _ => throw new ArgumentOutOfRangeException(
                nameof(release),
                release,
                "The release is not one the tests run against."
            ),
        };
}
