// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A cluster of three members of etcd 3.5 that one test class owns, whose fault pauses the leader until another member
/// leads.
/// </summary>
public sealed class EtcdFailoverCluster35() : EtcdFaultCluster(EtcdImages.Release35, false);
