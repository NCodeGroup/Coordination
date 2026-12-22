// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulSettingsTests
{
    private static Uri Address { get; } = new("http://127.0.0.1:8500/");

    #region BlockingTimeout Property Tests

    [Fact]
    public void BlockingTimeout_Defaults_IsSixtyThreeAndAnEighthSeconds()
    {
        var settings = new ConsulSettings(Address, "ncode/");
        var expected = TimeSpan.FromSeconds(63.125);

        Assert.Equal(expected, settings.BlockingTimeout);
    }

    [Fact]
    public void BlockingTimeout_OwnSettings_IsTheWaitItsSixteenthAndTheRequestTimeout()
    {
        var settings = new ConsulSettings(Address, "ncode/")
        {
            RequestTimeout = TimeSpan.FromSeconds(4),
            BlockingWait = TimeSpan.FromSeconds(32),
        };
        var expected = TimeSpan.FromSeconds(38);

        Assert.Equal(expected, settings.BlockingTimeout);
    }

    #endregion
}
