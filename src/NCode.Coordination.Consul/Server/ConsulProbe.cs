// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Expiry;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The probe that refuses a Consul deployment that the provider can't keep its declarations on.
/// </summary>
/// <param name="server">The seam that sends the requests to Consul.</param>
/// <param name="keys">The key encoding, which names the probe's key.</param>
/// <param name="profile">The profile whose requirements the datacenter must meet.</param>
/// <param name="tokens">The source of the token that names the probe's key.</param>
// ADR-1039 rules 2, 7 and 9.
internal sealed class ConsulProbe(
    ConsulServer server,
    ConsulKeys keys,
    ConsulProfile profile,
    IConsulTokens tokens
)
{
    /// <summary>
    /// The message that refuses a host's client whose timeout would end a blocking query before it answers.
    /// </summary>
    public const string ClientTimeoutMessage =
        "The host's HttpClient for the Consul provider must have an infinite Timeout, or one longer than its longest request: set HttpClient.Timeout to Timeout.InfiniteTimeSpan.";

    /// <summary>
    /// The message that refuses a datacenter that knows no leader.
    /// </summary>
    private const string NoLeaderMessage = "The Consul datacenter knows no leader.";

    /// <summary>
    /// The name of the session that the probe creates and destroys.
    /// </summary>
    private const string SessionName = "ncode-coordination-probe";

    /// <summary>
    /// Gets the oldest Consul release that the provider supports.
    /// </summary>
    public static Version MinimumVersion { get; } = new(2, 0, 0);

    /// <summary>
    /// Gets the seam that sends the requests to Consul.
    /// </summary>
    private ConsulServer Server { get; } = server;

    /// <summary>
    /// Gets the key encoding, which names the probe's key.
    /// </summary>
    private ConsulKeys Keys { get; } = keys;

    /// <summary>
    /// Gets the profile whose requirements the datacenter must meet.
    /// </summary>
    private ConsulProfile Profile { get; } = profile;

    /// <summary>
    /// Gets the source of the token that names the probe's key.
    /// </summary>
    private IConsulTokens Tokens { get; } = tokens;

    /// <summary>
    /// Determines whether the provider supports a release of Consul.
    /// </summary>
    /// <param name="version">The version that the agent reports, such as <c>2.1.1</c>.</param>
    /// <returns>
    /// True when the text before any '-' or '+' is a version with a build part that is at least
    /// <see cref="MinimumVersion"/>.
    /// </returns>
    public static bool IsSupportedVersion(string? version)
    {
        if (version is null)
        {
            return false;
        }

        var text = version.AsSpan();
        var end = text.IndexOfAny('-', '+');
        var core = end < 0 ? text : text[..end];

        return Version.TryParse(core, out var parsed)
            && parsed.Build >= 0
            && parsed >= MinimumVersion;
    }

    /// <summary>
    /// Refuses an agent that runs a release the provider doesn't support.
    /// </summary>
    /// <param name="version">The version that the agent reports.</param>
    /// <exception cref="ArgumentNullException">The version is null.</exception>
    /// <exception cref="CoordinationException">The agent is refused.</exception>
    public static void CheckVersion(ConsulVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (!IsSupportedVersion(version.HumanVersion))
        {
            throw Unsupported(
                $"The Consul agent runs release '{version.HumanVersion}', and the provider needs Consul {MinimumVersion} or later."
            );
        }
    }

    /// <summary>
    /// Refuses a datacenter that knows no leader.
    /// </summary>
    /// <param name="leader">The address of the leader, or an empty string when there is none.</param>
    /// <exception cref="ArgumentNullException">The leader is null.</exception>
    /// <exception cref="CoordinationException">The datacenter is refused.</exception>
    public static void CheckLeader(string leader)
    {
        ArgumentNullException.ThrowIfNull(leader);

        if (leader.Length == 0)
        {
            throw Unsupported(NoLeaderMessage);
        }
    }

    /// <summary>
    /// Refuses a datacenter that has fewer servers than a profile needs.
    /// </summary>
    /// <param name="peers">The addresses of the servers of the datacenter.</param>
    /// <param name="profile">The profile whose requirement the datacenter must meet.</param>
    /// <exception cref="ArgumentNullException">The profile is null.</exception>
    /// <exception cref="CoordinationException">The datacenter is refused.</exception>
    public static void CheckPeers(ImmutableArray<string> peers, ConsulProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var count = peers.IsDefault ? 0 : peers.Length;
        if (count < profile.MinimumServers)
        {
            throw Unsupported(
                $"The Consul datacenter has {count} servers, and the profile '{profile.Name}' needs {profile.MinimumServers} or more."
            );
        }
    }

    /// <summary>
    /// Runs the probe: refuses what the provider can't use, and writes and deletes a key and creates and destroys a
    /// session to prove the token may.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the probe.</param>
    /// <returns>A task that completes when the datacenter and the token are usable.</returns>
    /// <exception cref="CoordinationException">
    /// The probe refused the deployment, or Consul could not be reached or failed.
    /// </exception>
    public async ValueTask RunAsync(CancellationToken cancellationToken)
    {
        if (Server.ClientTimeoutTooShort)
        {
            throw Unsupported(ClientTimeoutMessage);
        }

        var version = await Server.VersionAsync(cancellationToken).ConfigureAwait(false);
        CheckVersion(version);

        var leader = await Server.LeaderAsync(cancellationToken).ConfigureAwait(false);
        CheckLeader(leader);

        var peers = await Server.PeersAsync(cancellationToken).ConfigureAwait(false);
        CheckPeers(peers, Profile);

        await WriteAndDeleteKeyAsync(cancellationToken).ConfigureAwait(false);
        await CreateAndDestroySessionAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the exception that refuses a deployment.
    /// </summary>
    /// <param name="message">The reason the probe refuses.</param>
    /// <returns>The exception, whose code is <c>unsupported</c> and whose outcome is known.</returns>
    private static CoordinationException Unsupported(string message) =>
        new(CoordinationErrorCodes.Unsupported, false, message);

    /// <summary>
    /// Writes a key under the probe's prefix, and deletes it.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the calls.</param>
    /// <returns>A task that completes when the key is deleted.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask WriteAndDeleteKeyAsync(CancellationToken cancellationToken)
    {
        var token = Tokens.NextProbeToken();
        var path = Keys.ForProbe(token);
        byte[] value = [1];

        await Server.PutAsync(path, value, cancellationToken).ConfigureAwait(false);
        await Server.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a session that holds no key and no node check, and destroys it.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the calls.</param>
    /// <returns>A task that completes when the session is destroyed.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask CreateAndDestroySessionAsync(CancellationToken cancellationToken)
    {
        // The probe destroys its session at once, so it asks for the shortest time to live that Consul grants.
        var create = new ConsulSessionCreateRequest
        {
            Name = SessionName,
            Ttl = ConsulSessionTerm.Format(ConsulSessionTerm.MinimumSeconds),
            Behavior = ConsulSessionCreateRequest.DeleteBehavior,
            LockDelay = ConsulSessionCreateRequest.NoLockDelay,
            NodeChecks = [],
        };

        var id = await Server.CreateSessionAsync(create, cancellationToken).ConfigureAwait(false);
        await Server.DestroySessionAsync(id, cancellationToken).ConfigureAwait(false);
    }
}
