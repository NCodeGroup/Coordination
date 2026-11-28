// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Testing;

namespace NCode.Coordination.InProcess.Tests;

/// <summary>
/// The notification suite on a target whose outage never ends, which a test runs by hand; it isn't public, so xUnit
/// doesn't run its tests itself.
/// </summary>
internal sealed class EndlessDroppingNotificationContract : NotificationContractTests
{
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => InProcessConformance.CreateEndlessDroppingTargetAsync(cancellationToken);
}
