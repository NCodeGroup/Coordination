// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A cluster of three servers of Consul 2.0 that one test class owns, whose fault pauses the leader until another server
/// leads.
/// </summary>
public sealed class ConsulFailoverCluster20() : ConsulFaultCluster(ConsulImages.Release20, false);
