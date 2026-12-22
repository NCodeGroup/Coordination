// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// A cluster of three members of etcd 3.7 that one test class owns, whose fault pauses the leader until another member
/// leads.
/// </summary>
public sealed class EtcdFailoverCluster37() : EtcdFaultCluster(EtcdImages.Release37, false);
