// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Xunit.Sdk;

namespace NCode.Coordination.InProcess.Tests;

public sealed class EndlessDropNotificationRunTests
{
    [Fact]
    public async Task ConcurrentRun_WhenNoClosingPublishReturns_Fails()
    {
        var suite = new EndlessDroppingNotificationContract();
        await suite.InitializeAsync();
        try
        {
            var exception = await Assert.ThrowsAsync<TrueException>(
                suite.ConcurrentRun_WhenConnectionsDrop_DeliversAsDeclared
            );

            Assert.Contains(
                "No closing message was published",
                exception.Message,
                StringComparison.Ordinal
            );
        }
        finally
        {
            await suite.DisposeAsync();
        }
    }
}
