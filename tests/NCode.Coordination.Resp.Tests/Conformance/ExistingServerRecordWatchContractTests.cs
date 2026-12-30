// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Testing;

namespace NCode.Coordination.Resp.Tests.Conformance;

/// <summary>
/// Runs the record watch contract suite against the existing Valkey server that the environment names.
/// </summary>
public sealed class ExistingServerRecordWatchContractTests : RecordWatchContractTests
{
    /// <inheritdoc />
    protected override ValueTask<ConformanceTarget> CreateTargetAsync(
        CancellationToken cancellationToken
    ) => RespConformance.CreateExistingServerTargetAsync(cancellationToken);
}
