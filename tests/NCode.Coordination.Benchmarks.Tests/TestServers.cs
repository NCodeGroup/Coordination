// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Benchmarks.Tests;

internal static class TestServers
{
    public static BenchmarkServerDefinition CreateUnstartable(
        string name,
        string endpointValue = "host:port",
        string endpointHelp = "a running server"
    ) =>
        new(name, endpointValue, endpointHelp, (_, _) =>
            ValueTask.FromException<BenchmarkServer>(
                new InvalidOperationException("Nothing starts a server in these tests.")
            )
        );
}
