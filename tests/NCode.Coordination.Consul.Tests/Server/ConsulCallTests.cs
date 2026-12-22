// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulCallTests
{
    private const string ExtensionName = "consul.unknown";
    private const string ValueName = "value";

    private static OperationOptions WithExtension { get; } =
        new() { Extensions = ImmutableDictionary<string, string>.Empty.Add(ExtensionName, "on") };

    #region Check Tests

    [Fact]
    public void Check_NoOptions_Passes()
    {
        var exception = Record.Exception(() =>
            ConsulCall.Check(null, TestContext.Current.CancellationToken)
        );

        Assert.Null(exception);
    }

    [Fact]
    public void Check_OptionsWithoutExtensions_Passes()
    {
        var options = new OperationOptions();

        var exception = Record.Exception(() =>
            ConsulCall.Check(options, TestContext.Current.CancellationToken)
        );

        Assert.Null(exception);
    }

    [Fact]
    public void Check_OptionsWithAnExtension_ThrowsUnsupported()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulCall.Check(WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public void Check_OptionsWithAnExtension_FailsKnownNotApplied()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulCall.Check(WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public void Check_OptionsWithAnExtension_NamesTheExtension()
    {
        const string expected =
            "The Consul provider honors no option extension on this operation, and 'consul.unknown' was given.";

        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulCall.Check(WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public void Check_CanceledToken_ThrowsOperationCanceled()
    {
        var canceled = new CancellationToken(canceled: true);

        var exception = Assert.Throws<OperationCanceledException>(() =>
            ConsulCall.Check(null, canceled)
        );

        Assert.Equal(canceled, exception.CancellationToken);
    }

    #endregion

    #region ValueTooLongMessage Property Tests

    [Fact]
    public void ValueTooLongMessage_Always_NamesTheLargestValue()
    {
        const string expected = "A value has at most 65,536 bytes.";

        Assert.Equal(expected, ConsulCall.ValueTooLongMessage);
    }

    #endregion

    #region CheckValue Tests

    [Fact]
    public void CheckValue_LargestValue_Passes()
    {
        var value = new byte[CoordinationLimits.MaxValueLength];

        var exception = Record.Exception(() => ConsulCall.CheckValue(value, ValueName));

        Assert.Null(exception);
    }

    [Fact]
    public void CheckValue_LongerValue_ThrowsForTheParameter()
    {
        var value = new byte[CoordinationLimits.MaxValueLength + 1];

        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulCall.CheckValue(value, ValueName)
        );

        Assert.Equal(ValueName, exception.ParamName);
    }

    [Fact]
    public void CheckValue_LongerValue_ThrowsTheValueTooLongMessage()
    {
        var value = new byte[CoordinationLimits.MaxValueLength + 1];

        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulCall.CheckValue(value, ValueName)
        );

        Assert.StartsWith(
            ConsulCall.ValueTooLongMessage,
            exception.Message,
            StringComparison.Ordinal
        );
    }

    #endregion
}
