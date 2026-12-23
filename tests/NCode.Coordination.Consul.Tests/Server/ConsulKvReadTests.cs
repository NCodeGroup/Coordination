// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server.Tests;

public sealed class ConsulKvReadTests
{
    private const string FirstPath = "ncode-coordination/prod/ttcell/_r/ta/";

    private const string SecondPath = "ncode-coordination/prod/ttcell/_r/tb/";

    private const ulong ReadIndex = 7;

    #region First Property Tests

    [Fact]
    public void First_ReadThatFoundNoEntry_IsNull()
    {
        var found = new ConsulKvRead([], ReadIndex);

        Assert.Null(found.First);
    }

    [Fact]
    public void First_ReadThatFoundEntries_IsTheFirstEntry()
    {
        var first = new ConsulKvEntry { Key = FirstPath };
        var second = new ConsulKvEntry { Key = SecondPath };
        var found = new ConsulKvRead([first, second], ReadIndex);

        Assert.Same(first, found.First);
    }

    #endregion
}
