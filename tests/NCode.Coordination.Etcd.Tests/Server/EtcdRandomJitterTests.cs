// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdRandomJitterTests
{
    #region Next Tests

    [Fact]
    public void Next_Ceiling_DrawsWholeMillisecondsFromZeroToTheCeiling()
    {
        var jitter = new EtcdRandomJitter();
        var ceiling = TimeSpan.FromMilliseconds(3);
        var draws = new HashSet<TimeSpan>();

        for (var i = 0; i < 200; i++)
        {
            var draw = jitter.Next(ceiling);
            draws.Add(draw);
        }

        Assert.All(draws, draw =>
        {
            Assert.InRange(draw, TimeSpan.Zero, ceiling);
            Assert.Equal(0, draw.Ticks % TimeSpan.TicksPerMillisecond);
        });
        Assert.True(draws.Count > 1);
    }

    #endregion
}
