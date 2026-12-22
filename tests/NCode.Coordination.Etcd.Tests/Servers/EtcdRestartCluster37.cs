// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A cluster of three members of etcd 3.7 that one test class owns, whose fault stops the leader and starts it again.
/// </summary>
public sealed class EtcdRestartCluster37() : EtcdFaultCluster(EtcdImages.Release37, true);
