// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdRandomTokensTests
{
    #region NextProbeToken Tests

    [Fact]
    public void NextProbeToken_Always_IsSixteenLowercaseHexDigits()
    {
        var tokens = new EtcdRandomTokens();

        var token = tokens.NextProbeToken();

        Assert.Matches(@"^[0-9a-f]{16}\z", token);
    }

    [Fact]
    public void NextProbeToken_CalledTwice_GivesDifferentTokens()
    {
        var tokens = new EtcdRandomTokens();

        var first = tokens.NextProbeToken();
        var second = tokens.NextProbeToken();

        Assert.NotEqual(first, second);
    }

    #endregion

    #region NextOwnerToken Tests

    [Fact]
    public void NextOwnerToken_Always_IsTwentyTwoBase64UrlCharacters()
    {
        var tokens = new EtcdRandomTokens();

        var token = tokens.NextOwnerToken();

        Assert.Matches(@"^[A-Za-z0-9_-]{22}\z", token);
    }

    [Fact]
    public void NextOwnerToken_CalledTwice_GivesDifferentTokens()
    {
        var tokens = new EtcdRandomTokens();

        var first = tokens.NextOwnerToken();
        var second = tokens.NextOwnerToken();

        Assert.NotEqual(first, second);
    }

    #endregion
}
