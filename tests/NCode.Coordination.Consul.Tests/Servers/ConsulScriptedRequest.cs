// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// A request that a scripted Consul received.
/// </summary>
/// <param name="Method">The method of the request.</param>
/// <param name="Target">The path and the query of the request.</param>
/// <param name="Body">The body of the request, empty for none.</param>
internal sealed record ConsulScriptedRequest(HttpMethod Method, string Target, string Body);
