// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.InProcess.Tests;

namespace NCode.Coordination.Recipes.Tests;

public sealed class RecipeLeaseExtensionsTests
{
    #region ReleaseQuietlyAsync Tests

    [Fact]
    public async Task ReleaseQuietlyAsync_WhenTheLoggerIsNull_ThrowsNamingTheLogger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = InProcessTesting.CreateTime();
        await using var services = RecipeTesting.Build(time);
        var leases = services.GetRequiredService<ILeaseService>();
        var session = await RecipeTesting.OpenSessionAsync(services, cancellationToken);
        var terms = LeaseTerms.ForSession(session);
        var resource = RecipeTesting.Keyspace.CreateKey("resource");
        var acquired = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
        var grant = acquired.Grant;
        Assert.NotNull(grant);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await leases.ReleaseQuietlyAsync(grant, null!, null, cancellationToken)
        );

        Assert.Equal("logger", exception.ParamName);
    }

    [Fact]
    public async Task ReleaseQuietlyAsync_WhenTheLeaseServiceIsNull_ThrowsNamingTheLeases()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = InProcessTesting.CreateTime();
        await using var services = RecipeTesting.Build(time);
        var leases = services.GetRequiredService<ILeaseService>();
        var session = await RecipeTesting.OpenSessionAsync(services, cancellationToken);
        var terms = LeaseTerms.ForSession(session);
        var resource = RecipeTesting.Keyspace.CreateKey("resource");
        var acquired = await leases.TryAcquireAsync(resource, terms, null, cancellationToken);
        var grant = acquired.Grant;
        Assert.NotNull(grant);
        ILeaseService? missing = null;
        var logger = NullLogger<RecipeLeaseExtensionsTests>.Instance;

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await missing!.ReleaseQuietlyAsync(grant, logger, null, cancellationToken)
        );

        Assert.Equal("leases", exception.ParamName);
    }

    #endregion
}
