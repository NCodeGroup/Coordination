// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulCallTests
{
    private const string ExtensionName = "consul.unknown";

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
}
