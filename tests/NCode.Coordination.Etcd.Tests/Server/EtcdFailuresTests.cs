// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdFailuresTests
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

        var isNotSent = EtcdFailures.IsNotSent(exception);

        Assert.Equal(expected, isNotSent);
    }

    [Fact]
    public void IsNotSent_NullException_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdFailures.IsNotSent(null!));

        Assert.Equal("exception", exception.ParamName);
    }

    #endregion

    #region NotSent Tests

    [Fact]
    public void NotSent_Exception_IsKnownUnavailableWithInner()
    {
        const string expected = EtcdFailures.FailedPrefix + "it was not sent: refused";
        var inner = new HttpRequestException(HttpRequestError.ConnectionError, "refused");

        var result = EtcdFailures.NotSent(inner);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.False(result.OutcomeUnknown);
        Assert.Equal(expected, result.Message);
        Assert.Same(inner, result.InnerException);
    }

    [Fact]
    public void NotSent_NullInner_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdFailures.NotSent(null!));

        Assert.Equal("inner", exception.ParamName);
    }

    #endregion

    #region Lost Tests

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lost_Exception_IsUnavailableAndUnknownOnlyForWrite(bool write)
    {
        const string expected = EtcdFailures.FailedPrefix + "it got no answer: ended";
        var inner = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");

        var result = EtcdFailures.Lost(inner, write);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.Equal(write, result.OutcomeUnknown);
        Assert.Equal(expected, result.Message);
        Assert.Same(inner, result.InnerException);
    }

    [Fact]
    public void Lost_NullInner_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => EtcdFailures.Lost(null!, true));

        Assert.Equal("inner", exception.ParamName);
    }

    #endregion

    #region FromStatus Tests

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, CoordinationErrorCodes.LimitExceeded)]
    [InlineData(HttpStatusCode.Unauthorized, CoordinationErrorCodes.AccessDenied)]
    [InlineData(HttpStatusCode.Forbidden, CoordinationErrorCodes.AccessDenied)]
    [InlineData(HttpStatusCode.TooManyRequests, CoordinationErrorCodes.Unavailable)]
    public void FromStatus_KnownStatusOfWrite_IsKnown(HttpStatusCode status, string code)
    {
        var result = EtcdFailures.FromStatus(status, null, true);

        Assert.Equal(code, result.Code);
        Assert.False(result.OutcomeUnknown);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Conflict)]
    public void FromStatus_OtherStatusOfWrite_IsUnavailableAndUnknown(HttpStatusCode status)
    {
        var result = EtcdFailures.FromStatus(status, null, true);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.True(result.OutcomeUnknown);
    }

    [Fact]
    public void FromStatus_OtherStatusOfRead_IsUnavailableAndKnown()
    {
        var result = EtcdFailures.FromStatus(HttpStatusCode.GatewayTimeout, null, false);

        Assert.Equal(CoordinationErrorCodes.Unavailable, result.Code);
        Assert.False(result.OutcomeUnknown);
    }

    [Fact]
    public void FromStatus_Body_UsesDescribeAsMessage()
    {
        var body = new EtcdErrorResponse { Code = 3, Message = "too large" };

        var result = EtcdFailures.FromStatus(HttpStatusCode.BadRequest, body, true);

        var expected = EtcdFailures.Describe(HttpStatusCode.BadRequest, body);

        Assert.Equal(expected, result.Message);
    }

    #endregion

    #region Describe Tests

    [Fact]
    public void Describe_Body_NamesStatusCodeAndMessage()
    {
        const string expected =
            EtcdFailures.FailedPrefix + "the server answered 503 with code 14: no leader";
        var body = new EtcdErrorResponse { Code = 14, Message = "no leader" };

        var result = EtcdFailures.Describe(HttpStatusCode.ServiceUnavailable, body);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Describe_NoBody_NamesStatusOnly()
    {
        const string expected = EtcdFailures.FailedPrefix + "the server answered 503.";

        var result = EtcdFailures.Describe(HttpStatusCode.ServiceUnavailable, null);

        Assert.Equal(expected, result);
    }

    #endregion
}
