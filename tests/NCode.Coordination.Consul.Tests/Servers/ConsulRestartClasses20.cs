// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// The test classes that share the cluster of three Consul 2.0 servers whose fault stops the leader and starts it
/// again, so that they run one after another and no two of their faults meet.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ConsulRestartClasses20 : ICollectionFixture<ConsulRestartCluster20>
{
    /// <summary>
    /// The name of the collection.
    /// </summary>
    public const string Name = "Consul 2.0 restart";
}
