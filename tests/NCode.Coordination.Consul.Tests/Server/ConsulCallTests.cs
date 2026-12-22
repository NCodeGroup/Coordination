// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulCallTests
{
    private const string ExtensionName = "consul.unknown";
    private const string ValueName = "value";
    private const string RefusedMessage =
        "The Consul provider doesn't honor the option extension 'consul.unknown' on this operation.";
    private const string LockDelayMessage =
        "The extension 'consul.lock-delay' takes a whole number of milliseconds or seconds, such as 500ms or 15s, from 0 to 60 seconds.";
    private const string NoLockDelay = "0s";

    private static OperationOptions WithExtension { get; } =
        new() { Extensions = ImmutableDictionary<string, string>.Empty.Add(ExtensionName, "on") };

    private static OperationOptions WithLockDelay(string value) =>
        new()
        {
            Extensions = ImmutableDictionary<string, string>.Empty.Add(
                ConsulCall.LockDelayExtension,
                value
            ),
        };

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
        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulCall.Check(WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(RefusedMessage, exception.Message);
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

    #region LockDelayMessage Property Tests

    [Fact]
    public void LockDelayMessage_Always_NamesTheExtensionAndTheLongestDelay()
    {
        Assert.Equal(LockDelayMessage, ConsulCall.LockDelayMessage);
    }

    #endregion

    #region LockDelayOf Tests

    [Fact]
    public void LockDelayOf_NoOptions_ReturnsNoLockDelay()
    {
        var delay = ConsulCall.LockDelayOf(null, TestContext.Current.CancellationToken);

        Assert.Equal(NoLockDelay, delay);
    }

    [Fact]
    public void LockDelayOf_OptionsWithoutExtensions_ReturnsNoLockDelay()
    {
        var options = new OperationOptions();

        var delay = ConsulCall.LockDelayOf(options, TestContext.Current.CancellationToken);

        Assert.Equal(NoLockDelay, delay);
    }

    [Theory]
    [InlineData("0s", "0ms")]
    [InlineData("500ms", "500ms")]
    [InlineData("15s", "15000ms")]
    [InlineData("60s", "60000ms")]
    [InlineData("60000ms", "60000ms")]
    public void LockDelayOf_LockDelay_ReturnsItsMilliseconds(string value, string expected)
    {
        var options = WithLockDelay(value);

        var delay = ConsulCall.LockDelayOf(options, TestContext.Current.CancellationToken);

        Assert.Equal(expected, delay);
    }

    [Theory]
    [InlineData("")]
    [InlineData("15")]
    [InlineData("1.5s")]
    [InlineData("-1s")]
    [InlineData("15m")]
    [InlineData("61s")]
    [InlineData("60001ms")]
    public void LockDelayOf_LockDelayConsulDoesNotTake_ThrowsForTheOptions(string value)
    {
        var options = WithLockDelay(value);

        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulCall.LockDelayOf(options, TestContext.Current.CancellationToken)
        );

        Assert.Equal("options", exception.ParamName);
    }

    [Theory]
    [InlineData("15")]
    [InlineData("61s")]
    public void LockDelayOf_LockDelayConsulDoesNotTake_ThrowsTheLockDelayMessage(string value)
    {
        var options = WithLockDelay(value);

        var exception = Assert.Throws<ArgumentException>(() =>
            ConsulCall.LockDelayOf(options, TestContext.Current.CancellationToken)
        );

        Assert.StartsWith(LockDelayMessage, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LockDelayOf_OptionsWithAnotherExtension_ThrowsUnsupported()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulCall.LockDelayOf(WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(CoordinationErrorCodes.Unsupported, exception.Code);
    }

    [Fact]
    public void LockDelayOf_OptionsWithAnotherExtension_NamesTheExtension()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            ConsulCall.LockDelayOf(WithExtension, TestContext.Current.CancellationToken)
        );

        Assert.Equal(RefusedMessage, exception.Message);
    }

    [Fact]
    public void LockDelayOf_CanceledToken_ThrowsOperationCanceled()
    {
        var canceled = new CancellationToken(canceled: true);

        var exception = Assert.Throws<OperationCanceledException>(() =>
            ConsulCall.LockDelayOf(null, canceled)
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
