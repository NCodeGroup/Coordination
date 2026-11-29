// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Benchmarks.Servers;

/// <summary>
/// A server that the benchmark runs against.
/// </summary>
/// <param name="Name">The name of the server, <c>valkey</c> or <c>garnet</c>.</param>
/// <param name="Endpoint">The <c>host:port</c> the server listens on.</param>
/// <param name="Profile">The provider profile that matches the server.</param>
internal sealed record BenchmarkServer(string Name, string Endpoint, RespProfile Profile);
