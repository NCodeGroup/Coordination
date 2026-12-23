// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Consul.Server;

namespace NCode.Coordination.Consul.Watches.Tests;

public sealed class ConsulWatchTargetTests
{
    private const string Path = "ncode-coordination/prod/ttcell/_r/ta/";

    #region Constructor Tests

    [Fact]
    public void Constructor_NullPath_Throws()
    {
        var read = new ConsulRead();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            new ConsulWatchTarget(null!, read)
        );

        Assert.Equal("path", exception.ParamName);
    }

    #endregion

    #region Path Property Tests

    [Fact]
    public void Path_Always_IsThePathGiven()
    {
        var read = new ConsulRead();

        var target = new ConsulWatchTarget(Path, read);

        Assert.Equal(Path, target.Path);
    }

    #endregion

    #region Read Property Tests

    [Fact]
    public void Read_Always_IsTheReadGiven()
    {
        var read = new ConsulRead { Recurse = true };

        var target = new ConsulWatchTarget(Path, read);

        Assert.Equal(read, target.Read);
    }

    #endregion
}
