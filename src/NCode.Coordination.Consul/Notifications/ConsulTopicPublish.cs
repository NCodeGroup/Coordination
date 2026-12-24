// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Notifications;

/// <summary>
/// One call to publish a message to a topic.
/// </summary>
/// <param name="Topic">The topic.</param>
/// <param name="Path">The path of the topic's key.</param>
/// <param name="Payload">The payload of the message.</param>
internal sealed record ConsulTopicPublish(CoordinationKey Topic, string Path, byte[] Payload);
