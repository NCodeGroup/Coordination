// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordPagesTests
{
    private static ReadOnlySpan<byte> PrefixKey => "p/prod/_r/tcfg/"u8;

    #region TokenAfter Tests

    [Fact]
    public void TokenAfter_ThePrefixesOwnKey_IsTheClosingSlash()
    {
        var token = EtcdRecordPages.TokenAfter(PrefixKey, PrefixKey);

        Assert.Equal("/", token);
    }

    [Fact]
    public void TokenAfter_AKeyBelowThePrefix_IsItsTextFromTheClosingSlash()
    {
        var token = EtcdRecordPages.TokenAfter(PrefixKey, "p/prod/_r/tcfg/ta/n7/"u8);

        Assert.Equal("/ta/n7/", token);
    }

    [Fact]
    public void TokenAfter_AKeyOutsideThePrefix_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            EtcdRecordPages.TokenAfter(PrefixKey, "p/prod/_r/tother/"u8)
        );

        Assert.Equal("lastKey", exception.ParamName);
    }

    #endregion

    #region TryStartAfter Tests

    [Fact]
    public void TryStartAfter_ATokenItWrote_StartsRightAfterTheTokensKey()
    {
        var lastKey = "p/prod/_r/tcfg/ta/"u8;
        var token = EtcdRecordPages.TokenAfter(PrefixKey, lastKey);

        var ok = EtcdRecordPages.TryStartAfter(PrefixKey, token, out var start);

        Assert.True(ok);
        Assert.NotNull(start);
        var startText = Encoding.ASCII.GetString(start);
        var againstLastKey = start.AsSpan().SequenceCompareTo(lastKey);
        var againstNextChild = start.AsSpan().SequenceCompareTo("p/prod/_r/tcfg/ta/n0/"u8);
        Assert.Equal("p/prod/_r/tcfg/ta/\0", startText);
        Assert.True(againstLastKey > 0);
        Assert.True(againstNextChild < 0);
    }

    [Theory]
    [InlineData("ta/")]
    [InlineData("/ta")]
    [InlineData("/t a/")]
    [InlineData("/t+a/")]
    [InlineData("/t\u00e9/")]
    public void TryStartAfter_ATokenItDidNotWrite_IsFalse(string token)
    {
        var ok = EtcdRecordPages.TryStartAfter(PrefixKey, token, out var start);

        Assert.False(ok);
        Assert.Null(start);
    }

    #endregion
}
