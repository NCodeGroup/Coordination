// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Text;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulRandomTokensTests
{
    private const int OwnerTokenLength = 22;

    private const int OwnerTokenBytes = 16;

    #region NextProbeToken Tests

    [Fact]
    public void NextProbeToken_Always_Is16LowercaseHexDigits()
    {
        var tokens = new ConsulRandomTokens();

        var token = tokens.NextProbeToken();

        Assert.Matches(@"^[0-9a-f]{16}\z", token);
    }

    #endregion

    #region NextOwnerToken Tests

    [Fact]
    public void NextOwnerToken_Always_Is22Base64UrlCharacters()
    {
        var tokens = new ConsulRandomTokens();

        var token = tokens.NextOwnerToken();

        Assert.Equal(OwnerTokenLength, token.Value.Length);
    }

    [Fact]
    public void NextOwnerToken_Always_Holds128Bits()
    {
        var tokens = new ConsulRandomTokens();

        var token = tokens.NextOwnerToken();

        var valid = Base64Url.IsValid(token.Value, out var length);
        Assert.True(valid);
        Assert.Equal(OwnerTokenBytes, length);
    }

    [Fact]
    public void NextOwnerToken_TwoDraws_Differ()
    {
        var tokens = new ConsulRandomTokens();

        var first = tokens.NextOwnerToken();
        var second = tokens.NextOwnerToken();

        Assert.NotEqual(first, second);
    }

    #endregion
}
