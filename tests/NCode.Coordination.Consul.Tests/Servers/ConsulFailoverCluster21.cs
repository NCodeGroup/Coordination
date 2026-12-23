// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A cluster of three servers of Consul 2.1 that a test class, or a collection of test classes that run one after
/// another, owns, whose fault pauses the leader until another server leads.
/// </summary>
public sealed class ConsulFailoverCluster21() : ConsulFaultCluster(ConsulImages.Release21, false);
