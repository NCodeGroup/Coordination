// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulSweepEntryTests
{
    #region None Property Tests

    [Fact]
    public void None_Always_HoldsNoOperation()
    {
        var none = ConsulSweepEntry.None;

        Assert.Empty(none.Operations);
    }

    [Fact]
    public void None_Always_LowersNoCount()
    {
        var none = ConsulSweepEntry.None;

        Assert.Null(none.Count);
    }

    #endregion
}
