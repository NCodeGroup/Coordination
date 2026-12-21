// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A clock whose timers fire at once, whatever their due time, so a test runs a loop that waits between two reads of
/// etcd without waiting.
/// </summary>
internal sealed class EtcdImmediateTime : TimeProvider
{
    /// <inheritdoc />
    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    ) => base.CreateTimer(callback, state, TimeSpan.Zero, period);
}
