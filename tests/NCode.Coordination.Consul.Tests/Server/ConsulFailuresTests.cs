// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulFailuresTests
{
    #region IsNotSent Tests

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, true)]
    [InlineData(HttpRequestError.ConnectionError, true)]
    [InlineData(HttpRequestError.SecureConnectionError, true)]
    [InlineData(HttpRequestError.ResponseEnded, false)]
    public void IsNotSent_Error_ReturnsExpected(HttpRequestError error, bool expected)
    {
        var exception = new HttpRequestException(error, "failed");

        var isNotSent = ConsulFailures.IsNotSent(exception);

        Assert.Equal(expected, isNotSent);
    }

    [Fact]
    public void IsNotSent_NullException_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulFailures.IsNotSent(null!));

        Assert.Equal("exception", exception.ParamName);
    }

    #endregion

    #region NotSent Tests

    [Fact]
    public void NotSent_Exception_IsKnownUnavailableWithInner()
    {
        const string expected = ConsulFailures.FailedPrefix + "it was not sent: refused";
        var inner = new HttpRequestException(HttpRequestError.ConnectionError, "refused");

        var result = ConsulFailures.NotSent(inner);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.False(result.OutcomeUnknown);
        Assert.Equal(expected, result.Message);
        Assert.Same(inner, result.InnerException);
    }

    [Fact]
    public void NotSent_NullInner_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => ConsulFailures.NotSent(null!));

        Assert.Equal("inner", exception.ParamName);
    }

    #endregion

    #region Lost Tests

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lost_Exception_IsUnavailableAndUnknownOnlyForWrite(bool write)
    {
        const string expected = ConsulFailures.FailedPrefix + "it got no answer: ended";
        var inner = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");

        var result = ConsulFailures.Lost(inner, write);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.Equal(write, result.OutcomeUnknown);
        Assert.Equal(expected, result.Message);
        Assert.Same(inner, result.InnerException);
    }

    [Fact]
    public void Lost_NullInner_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            ConsulFailures.Lost(null!, true)
        );

        Assert.Equal("inner", exception.ParamName);
    }

    #endregion

    #region FromStatus Tests

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, CoordinationErrorCodes.Unsupported)]
    [InlineData(HttpStatusCode.Forbidden, CoordinationErrorCodes.AccessDenied)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, CoordinationErrorCodes.LimitExceeded)]
    [InlineData(HttpStatusCode.TooManyRequests, CoordinationErrorCodes.Unavailable)]
    public void FromStatus_KnownStatusOfWrite_IsKnown(HttpStatusCode status, string code)
    {
        var result = ConsulFailures.FromStatus(status, null, true);

        Assert.Equal(code, result.Code);
        Assert.False(result.OutcomeUnknown);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public void FromStatus_OtherStatusOfWrite_IsUnavailableAndUnknown(HttpStatusCode status)
    {
        var result = ConsulFailures.FromStatus(status, null, true);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.True(result.OutcomeUnknown);
    }

    [Fact]
    public void FromStatus_OtherStatusOfRead_IsUnavailableAndKnown()
    {
        var result = ConsulFailures.FromStatus(HttpStatusCode.InternalServerError, null, false);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.False(result.OutcomeUnknown);
    }

    [Fact]
    public void FromStatus_Text_UsesDescribeAsMessage()
    {
        const string text = "Request body too large";

        var result = ConsulFailures.FromStatus(HttpStatusCode.RequestEntityTooLarge, text, true);

        var expected = ConsulFailures.Describe(HttpStatusCode.RequestEntityTooLarge, text);

        Assert.Equal(expected, result.Message);
    }

    #endregion

    #region Describe Tests

    [Fact]
    public void Describe_Text_NamesStatusAndText()
    {
        const string expected =
            ConsulFailures.FailedPrefix + "the server answered 500: No cluster leader";

        var result = ConsulFailures.Describe(
            HttpStatusCode.InternalServerError,
            "No cluster leader"
        );

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Describe_NoText_NamesStatusOnly(string? text)
    {
        const string expected = ConsulFailures.FailedPrefix + "the server answered 503.";

        var result = ConsulFailures.Describe(HttpStatusCode.ServiceUnavailable, text);

        Assert.Equal(expected, result);
    }

    #endregion
}
