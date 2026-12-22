// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulTxnOutcomeTests
{
    #region FirstFailedIndex Tests

    [Fact]
    public void FirstFailedIndex_AppliedTransaction_IsMinusOne()
    {
        var outcome = new ConsulTxnOutcome(true, [], []);

        var first = outcome.FirstFailedIndex();

        Assert.Equal(-1, first);
    }

    [Fact]
    public void FirstFailedIndex_FailuresOutOfOrder_IsTheLeastPosition()
    {
        var later = new ConsulTxnError { OpIndex = 3 };
        var earlier = new ConsulTxnError { OpIndex = 1 };
        var outcome = new ConsulTxnOutcome(false, [], [later, earlier]);

        var first = outcome.FirstFailedIndex();

        Assert.Equal(1, first);
    }

    #endregion
}
