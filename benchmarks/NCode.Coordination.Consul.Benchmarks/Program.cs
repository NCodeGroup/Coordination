// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Benchmarks;
using NCode.Coordination.Consul.Benchmarks;

using var cancellation = new CancellationTokenSource();
ConsoleCancelEventHandler onCancel = (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};
Console.CancelKeyPress += onCancel;

try
{
    return await BenchmarkCommand.RunAsync(
        ConsulBenchmark.Provider,
        args,
        Console.Out,
        cancellation.Token
    );
}
finally
{
    Console.CancelKeyPress -= onCancel;
}
