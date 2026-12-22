// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A cluster of three members of etcd 3.5 that one test class owns, whose fault stops the leader and starts it again.
/// </summary>
public sealed class EtcdRestartCluster35() : EtcdFaultCluster(EtcdImages.Release35, true);
