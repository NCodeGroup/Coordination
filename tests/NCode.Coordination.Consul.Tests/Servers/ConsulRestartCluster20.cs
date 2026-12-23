// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A cluster of three servers of Consul 2.0 that a collection of test classes owns, whose fault stops the leader and
/// starts it again.
/// </summary>
public sealed class ConsulRestartCluster20() : ConsulFaultCluster(ConsulImages.Release20, true);
