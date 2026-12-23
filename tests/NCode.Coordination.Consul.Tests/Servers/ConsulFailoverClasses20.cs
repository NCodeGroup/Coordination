// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// The test classes that share the cluster of three Consul 2.0 servers whose fault pauses the leader, so that they run
/// one after another and no two of their faults meet.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ConsulFailoverClasses20 : ICollectionFixture<ConsulFailoverCluster20>
{
    /// <summary>
    /// The name of the collection.
    /// </summary>
    public const string Name = "Consul 2.0 failover";
}
