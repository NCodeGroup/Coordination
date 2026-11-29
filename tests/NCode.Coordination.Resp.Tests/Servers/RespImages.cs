// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Tests.Servers;

// The benchmark compiles this file too (benchmarks/NCode.Coordination.Resp.Benchmarks), so both run against the same
// servers.
/// <summary>
/// The images the RESP provider's tests and benchmark run against.
/// </summary>
internal static class RespImages
{
    /// <summary>
    /// The Valkey image, pinned by its tag and the digest of its multi-architecture index.
    /// </summary>
    public const string Valkey =
        "valkey/valkey:9.2.0@sha256:1c2b25b09f354c66fe994733acdf12fcfd4bdf6f3bd92b88a93a70378d884056";

    /// <summary>
    /// The Garnet image, pinned by its tag and the digest of its multi-architecture index.
    /// </summary>
    public const string Garnet =
        "ghcr.io/microsoft/garnet:2.2.13@sha256:a5b11ca8292400a6239437c34c96aaa515a55ab3613ef2e41a33914405f89442";

    /// <summary>
    /// Gets the arguments that start Garnet with Lua scripting and Lua in transactions turned on, which the provider
    /// needs.
    /// </summary>
    public static IReadOnlyList<string> GarnetCommand { get; } =
    ["--lua", "--lua-transaction-mode", "true"];
}
