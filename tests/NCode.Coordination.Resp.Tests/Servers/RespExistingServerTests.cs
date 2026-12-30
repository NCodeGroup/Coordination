// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Resp.Tests.Servers;

public sealed class RespExistingServerTests
{
    private const string ConfigurationString = "cache.example:6379,ssl=true";

    #region Read Tests

    [Fact]
    public void Read_WhenUnset_ReturnsNull()
    {
        var configuration = RespExistingServer.Read(null);

        Assert.Null(configuration);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Read_WhenEmptyOrWhiteSpace_ReturnsNull(string value)
    {
        var configuration = RespExistingServer.Read(value);

        Assert.Null(configuration);
    }

    [Fact]
    public void Read_WhenSet_ReturnsValueWithoutSurroundingWhiteSpace()
    {
        var configuration = RespExistingServer.Read(" " + ConfigurationString + " ");

        Assert.Equal(ConfigurationString, configuration);
    }

    #endregion

    #region SkipReason Property Tests

    [Fact]
    public void SkipReason_NamesVariable()
    {
        Assert.Contains(RespExistingServer.EnvironmentVariable, RespExistingServer.SkipReason);
    }

    #endregion
}
