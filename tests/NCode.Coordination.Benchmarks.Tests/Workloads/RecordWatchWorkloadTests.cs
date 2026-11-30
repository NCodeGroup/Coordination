// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCode.Coordination.Benchmarks.Measurement;
using NCode.Coordination.Benchmarks.Workloads;

namespace NCode.Coordination.Benchmarks.Tests.Workloads;

public sealed class RecordWatchWorkloadTests
{
    private static readonly LoadSettings Settings = new(
        3,
        TimeSpan.Zero,
        TimeSpan.FromMilliseconds(50)
    );

    /// <summary>
    /// Runs the spread workload against the in-process provider, whose watch number <paramref name="failingWatch"/>
    /// fails on its read number <paramref name="failingRead"/>, and asserts that the run fails with that error.
    /// </summary>
    private static async ValueTask<FailingWatchService> RunFailingAsync(
        int failingWatch,
        int failingRead
    )
    {
        var workload = new RecordWatchWorkload(keyspacePerWorker: true);
        var cancellationToken = TestContext.Current.CancellationToken;

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddCoordination(coordination =>
            coordination
                .AddInProcessProvider()
                .Bind(new ProviderBinding(InProcessCoordinationBuilderExtensions.ProviderName))
        );

        using var host = builder.Build();
        await host.StartAsync(cancellationToken);
        try
        {
            var inner = host.Services.GetRequiredService<IRecordWatchService>();
            var failing = new FailingWatchService(inner, failingWatch, failingRead);
            var services = new WatchServices(host.Services, failing);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await workload.RunAsync(services, Settings, cancellationToken)
            );

            Assert.Equal(FailingWatchService.FailureMessage, exception.Message);
            return failing;
        }
        finally
        {
            await host.StopAsync(cancellationToken);
        }
    }

    #region RunAsync Tests

    [Fact]
    public async Task RunAsync_FirstReadFails_DisposesEveryEnumerator()
    {
        var failing = await RunFailingAsync(failingWatch: 2, failingRead: 1);

        Assert.Equal(2, failing.Watches);
        Assert.Equal(2, failing.Disposals);
    }

    [Fact]
    public async Task RunAsync_ReaderFails_DisposesEveryEnumerator()
    {
        var failing = await RunFailingAsync(failingWatch: 2, failingRead: 2);

        Assert.Equal(3, failing.Watches);
        Assert.Equal(3, failing.Disposals);
    }

    #endregion

    /// <summary>
    /// Wraps a watch service so that one of its watches fails on one of its reads, and counts the watches started and
    /// the enumerators disposed.
    /// </summary>
    private sealed class FailingWatchService(
        IRecordWatchService inner,
        int failingWatch,
        int failingRead
    ) : IRecordWatchService
    {
        public const string FailureMessage = "The watch fails.";

        private int _watches;
        private int _disposals;

        public int Watches => Volatile.Read(ref _watches);

        public int Disposals => Volatile.Read(ref _disposals);

        public IAsyncEnumerable<RecordChange> WatchKeyAsync(
            CoordinationKey key,
            Revision? after,
            OperationOptions? options,
            CancellationToken cancellationToken
        ) => inner.WatchKeyAsync(key, after, options, cancellationToken);

        public IAsyncEnumerable<RecordChange> WatchPrefixAsync(
            CoordinationKey prefix,
            Revision? after,
            OperationOptions? options,
            CancellationToken cancellationToken
        )
        {
            var number = Interlocked.Increment(ref _watches);
            var stream = inner.WatchPrefixAsync(prefix, after, options, cancellationToken);
            var readThatFails = number == failingWatch ? failingRead : 0;
            return new CountingStream(stream, readThatFails, CountDisposal);
        }

        private void CountDisposal() => Interlocked.Increment(ref _disposals);
    }

    /// <summary>
    /// A watch's stream, whose enumerator fails on one read and reports its disposal.
    /// </summary>
    private sealed class CountingStream(
        IAsyncEnumerable<RecordChange> inner,
        int readThatFails,
        Action onDisposed
    ) : IAsyncEnumerable<RecordChange>
    {
        public IAsyncEnumerator<RecordChange> GetAsyncEnumerator(
            CancellationToken cancellationToken = default
        )
        {
            var enumerator = inner.GetAsyncEnumerator(cancellationToken);
            return new CountingEnumerator(enumerator, readThatFails, onDisposed);
        }
    }

    private sealed class CountingEnumerator(
        IAsyncEnumerator<RecordChange> inner,
        int readThatFails,
        Action onDisposed
    ) : IAsyncEnumerator<RecordChange>
    {
        private int Reads { get; set; }

        public RecordChange Current => inner.Current;

        public ValueTask<bool> MoveNextAsync()
        {
            Reads++;
            return Reads == readThatFails
                ? ValueTask.FromException<bool>(
                    new InvalidOperationException(FailingWatchService.FailureMessage)
                )
                : inner.MoveNextAsync();
        }

        public ValueTask DisposeAsync()
        {
            onDisposed();
            return inner.DisposeAsync();
        }
    }

    /// <summary>
    /// A service provider that hands out the failing watch service and asks the host's provider for every other
    /// service.
    /// </summary>
    private sealed class WatchServices(IServiceProvider host, IRecordWatchService watches)
        : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IRecordWatchService) ? watches : host.GetService(serviceType);
    }
}
