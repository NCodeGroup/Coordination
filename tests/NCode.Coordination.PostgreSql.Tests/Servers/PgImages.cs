// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.PostgreSql.Tests.Servers;

// The benchmark compiles this file too (benchmarks/NCode.Coordination.PostgreSql.Benchmarks), so both run against the
// same servers.
/// <summary>
/// The images the PostgreSQL provider's tests and benchmark run against, and how each starts.
/// </summary>
internal static class PgImages
{
    /// <summary>
    /// The PostgreSQL 19 image the tests and benchmark run against, pinned by its tag and the digest of its
    /// multi-architecture index.
    /// </summary>
    public const string Image19 =
        "postgres:19.0@sha256:4ea94de574c17f0372722806c949757050fbb1cd7648410fe45d6bba275cc00e";

    /// <summary>
    /// The PostgreSQL 15 image the tests and benchmark run against, pinned by its tag and the digest of its
    /// multi-architecture index.
    /// </summary>
    public const string Image15 =
        "postgres:15.20@sha256:868b5ee219026c0f34c99d696d4494ccb3705cf1a18bed1e0b9de64d9c011ccd";

    /// <summary>
    /// The data volume of the PostgreSQL 19 image, which from PostgreSQL 18 holds a directory per major version.
    /// </summary>
    public const string DataPath19 = "/var/lib/postgresql";

    /// <summary>
    /// The data volume of the PostgreSQL 15 image, which is its data directory.
    /// </summary>
    public const string DataPath15 = "/var/lib/postgresql/data";

    /// <summary>
    /// Gets the arguments that start a server with the durability settings that the provider's probe requires, which
    /// override the module's defaults because the last <c>-c</c> wins.
    /// </summary>
    public static IReadOnlyList<string> DurableCommand { get; } =
    ["-c", "fsync=on", "-c", "full_page_writes=on", "-c", "synchronous_commit=on"];
}
