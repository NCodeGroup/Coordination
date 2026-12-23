// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests;

/// <summary>
/// A fake clock that stands still, whose timers fire as they are created, and that records each timer's due time, so
/// the pauses that a test meets take no time and the test reads how long they were.
/// </summary>
internal sealed class ImmediateTimeProvider : RecordingTimeProvider
{
    /// <inheritdoc />
    /// <remarks>
    /// The timer is due at once, so the fake clock fires it without moving.
    /// </remarks>
    protected override TimeSpan FireAfter(TimeSpan dueTime) => TimeSpan.Zero;
}
