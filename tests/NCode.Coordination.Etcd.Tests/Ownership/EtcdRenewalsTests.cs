// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Ownership.Tests;

public sealed class EtcdRenewalsTests
{
    private static Keyspace Keyspace { get; } = new("prod", "tcell");

    #region ThrowIfBoundToSession Tests

    [Fact]
    public void ThrowIfBoundToSession_TermsOfASession_ThrowsForTheParameter()
    {
        var session = new SessionId(Keyspace, "00000000000000ab");
        var terms = LeaseTerms.ForSession(session);

        var exception = Assert.Throws<ArgumentException>(() =>
            EtcdRenewals.ThrowIfBoundToSession(terms, "grant")
        );

        Assert.Equal("grant", exception.ParamName);
        Assert.StartsWith(EtcdRenewals.BoundToSessionMessage, exception.Message);
    }

    [Fact]
    public void ThrowIfBoundToSession_TermsOfATimeToLive_Returns()
    {
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var terms = LeaseTerms.ForTimeToLive(timeToLive);

        var exception = Record.Exception(() => EtcdRenewals.ThrowIfBoundToSession(terms, "grant"));

        Assert.Null(exception);
    }

    #endregion
}
