// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// What the servers of one test cluster are started from.
/// </summary>
/// <param name="Image">The image of each server.</param>
/// <param name="ServerCount">The number of servers.</param>
/// <param name="WithAcls">Whether each server turns ACLs on.</param>
internal readonly record struct ConsulClusterShape(string Image, int ServerCount, bool WithAcls);
