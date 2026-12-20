// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordPagesTests
{
    private static ReadOnlySpan<byte> PrefixKey => "p/prod/_r/tcfg/"u8;

    #region LimitOf Tests

    [Fact]
    public void LimitOf_ThePageFitsInTheAnswer_IsThePageLimit()
    {
        const int pageLimit = 10;

        var limit = EtcdRecordPages.LimitOf(pageLimit, EtcdSettings.DefaultMaxResponseBytes);

        Assert.Equal(pageLimit, limit);
    }

    [Fact]
    public void LimitOf_TheLargestPageAtTheDefaultMaxResponseBytes_IsTheRecordsThatFit()
    {
        var limit = EtcdRecordPages.LimitOf(
            CoordinationLimits.MaxPageSize,
            EtcdSettings.DefaultMaxResponseBytes
        );

        Assert.Equal(156, limit);
    }

    [Fact]
    public void LimitOf_OneByteShortOfThreeRecords_IsTwo()
    {
        const int maxResponseBytes =
            EtcdRecordPages.AnswerOverheadBytes + (3 * EtcdRecordPages.MaxListedRecordBytes) - 1;

        var limit = EtcdRecordPages.LimitOf(CoordinationLimits.MaxPageSize, maxResponseBytes);

        Assert.Equal(2, limit);
    }

    [Fact]
    public void LimitOf_ExactlyThreeRecords_IsThree()
    {
        const int maxResponseBytes =
            EtcdRecordPages.AnswerOverheadBytes + (3 * EtcdRecordPages.MaxListedRecordBytes);

        var limit = EtcdRecordPages.LimitOf(CoordinationLimits.MaxPageSize, maxResponseBytes);

        Assert.Equal(3, limit);
    }

    [Fact]
    public void LimitOf_TheLeastMaxResponseBytes_IsOne()
    {
        const int maxResponseBytes = 1_024;

        var limit = EtcdRecordPages.LimitOf(CoordinationLimits.MaxPageSize, maxResponseBytes);

        Assert.Equal(1, limit);
    }

    #endregion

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

    [Fact]
    public void TokenAfter_AKeyWithAByteOutsideAscii_IsUnavailableAndKnown()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordPages.TokenAfter(PrefixKey, "p/prod/_r/tcfg/t\u00e9/"u8)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        var inner = Assert.IsType<FormatException>(exception.InnerException);
        Assert.Equal(EtcdRecordPages.UnreadableKeyMessage, inner.Message);
        Assert.IsType<DecoderFallbackException>(inner.InnerException);
    }

    [Fact]
    public void TokenAfter_AKeyWithACharacterNoTokenHolds_IsUnavailableAndKnown()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordPages.TokenAfter(PrefixKey, "p/prod/_r/tcfg/t a/"u8)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        var inner = Assert.IsType<FormatException>(exception.InnerException);
        Assert.Equal(EtcdRecordPages.UnreadableKeyMessage, inner.Message);
        Assert.Null(inner.InnerException);
    }

    #endregion

    #region MaxListedRecordBytes Property Tests

    [Fact]
    public void MaxListedRecordBytes_TheLargestKeyAndEnvelopeInBase64_Is107076()
    {
        Assert.Equal(107_076, EtcdRecordPages.MaxListedRecordBytes);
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
