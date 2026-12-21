// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace NCode.Coordination.Consul.Tests;

public sealed class ConsulHostServicesTests
{
    #region From Tests

    [Fact]
    public async Task From_ServicesHoldBoth_ReturnsTheHostsOwn()
    {
        var time = new FakeTimeProvider();
        var loggerFactory = Mock.Of<ILoggerFactory>();
        var collection = new ServiceCollection();
        collection.AddSingleton<TimeProvider>(time);
        collection.AddSingleton(loggerFactory);
        await using var services = collection.BuildServiceProvider();

        var host = ConsulHostServices.From(services);

        Assert.Same(time, host.Time);
        Assert.Same(loggerFactory, host.LoggerFactory);
    }

    [Fact]
    public async Task From_NoServices_ReturnsTheDefaults()
    {
        var collection = new ServiceCollection();
        await using var services = collection.BuildServiceProvider();

        var host = ConsulHostServices.From(services);

        Assert.Same(TimeProvider.System, host.Time);
        Assert.Same(NullLoggerFactory.Instance, host.LoggerFactory);
    }

    #endregion
}
