// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdCallTests
{
    #region Check Tests

    [Fact]
    public void Check_NullOptions_Returns()
    {
        EtcdCall.Check(null, CancellationToken.None);
    }

    [Fact]
    public void Check_Extension_ThrowsUnsupportedNotApplied()
    {
        var options = new OperationOptions
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add("etcd.unknown", "on"),
        };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdCall.Check(options, CancellationToken.None)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains("etcd.unknown", exception.Message);
    }

    [Fact]
    public void Check_CanceledToken_ThrowsOperationCanceledException()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => EtcdCall.Check(null, cancellation.Token));
    }

    #endregion

    #region CheckValue Tests

    [Fact]
    public void CheckValue_LargestValue_Returns()
    {
        var value = new byte[CoordinationLimits.MaxValueLength];

        EtcdCall.CheckValue(value, "value");
    }

    [Fact]
    public void CheckValue_LongerValue_Throws()
    {
        var value = new byte[CoordinationLimits.MaxValueLength + 1];

        var exception = Assert.Throws<ArgumentException>(() => EtcdCall.CheckValue(value, "value"));

        Assert.Equal("value", exception.ParamName);
    }

    #endregion
}
