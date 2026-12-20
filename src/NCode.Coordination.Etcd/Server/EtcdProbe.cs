// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The probe that refuses an etcd deployment that the provider can't keep its declarations on.
/// </summary>
/// <param name="server">The seam that sends the requests to etcd.</param>
/// <param name="leases">The lease layer, which grants and revokes the probe's lease.</param>
/// <param name="keys">The key encoding, which names the probe's key.</param>
/// <param name="profile">The profile whose requirements the cluster must meet.</param>
/// <param name="tokens">The source of the token that names the probe's key.</param>
// ADR-1047 rules 2, 8 and 9.
internal sealed class EtcdProbe(
    EtcdServer server,
    EtcdLeases leases,
    EtcdKeys keys,
    EtcdProfile profile,
    IEtcdTokens tokens
)
{
    /// <summary>
    /// The message that refuses a host's client that has a timeout.
    /// </summary>
    public const string ClientTimeoutMessage =
        "The host's HttpClient for the etcd provider must have an infinite Timeout, since the provider's watch streams stay open: set HttpClient.Timeout to Timeout.InfiniteTimeSpan.";

    /// <summary>
    /// The message that refuses a first request that etcd answered as it does when it requires a user.
    /// </summary>
    public const string UserRequiredMessage =
        "The etcd server refused the probe's first request as it does when it requires a user: set EtcdProviderOptions.UserName and EtcdProviderOptions.Password.";

    /// <summary>
    /// The start of the message that refuses a member that reports errors.
    /// </summary>
    private const string ErrorsPrefix = "The etcd member reports errors: ";

    /// <summary>
    /// The message that refuses a member that knows no leader.
    /// </summary>
    private const string NoLeaderMessage = "The etcd member knows no leader.";

    /// <summary>
    /// The time to live, in seconds, of the lease that the probe grants and revokes.
    /// </summary>
    private const long ProbeLeaseSeconds = 2;

    /// <summary>
    /// Gets the oldest etcd release that the provider supports.
    /// </summary>
    public static Version MinimumVersion { get; } = new(3, 5, 0);

    /// <summary>
    /// Gets the seam that sends the requests to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server;

    /// <summary>
    /// Gets the lease layer, which grants and revokes the probe's lease.
    /// </summary>
    private EtcdLeases Leases { get; } = leases;

    /// <summary>
    /// Gets the key encoding, which names the probe's key.
    /// </summary>
    private EtcdKeys Keys { get; } = keys;

    /// <summary>
    /// Gets the profile whose requirements the cluster must meet.
    /// </summary>
    private EtcdProfile Profile { get; } = profile;

    /// <summary>
    /// Gets the source of the token that names the probe's key.
    /// </summary>
    private IEtcdTokens Tokens { get; } = tokens;

    /// <summary>
    /// Determines whether the provider supports a release of etcd.
    /// </summary>
    /// <param name="version">The version that a member reports, such as <c>3.7.4</c>.</param>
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
    /// Refuses a member that runs a release the provider doesn't support, reports errors or knows no leader.
    /// </summary>
    /// <param name="status">The status of the member.</param>
    /// <exception cref="ArgumentNullException">The status is null.</exception>
    /// <exception cref="CoordinationException">The member is refused.</exception>
    public static void CheckStatus(EtcdStatusResponse status)
    {
        ArgumentNullException.ThrowIfNull(status);

        if (!IsSupportedVersion(status.Version))
        {
            throw Unsupported(
                $"The etcd member runs release '{status.Version}', and the provider needs etcd {MinimumVersion} or later."
            );
        }

        if (status.Errors.Length > 0)
        {
            var joined = string.Join("; ", status.Errors);
            throw Unsupported(ErrorsPrefix + joined);
        }

        if (status.Leader == 0)
        {
            throw Unsupported(NoLeaderMessage);
        }
    }

    /// <summary>
    /// Refuses a cluster that has fewer voting members than a profile needs.
    /// </summary>
    /// <param name="members">The members of the cluster.</param>
    /// <param name="profile">The profile whose requirement the cluster must meet.</param>
    /// <exception cref="ArgumentNullException">The members or the profile is null.</exception>
    /// <exception cref="CoordinationException">The cluster is refused.</exception>
    public static void CheckMembers(EtcdMemberListResponse members, EtcdProfile profile)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(profile);

        var voters = members.Members.Count(member => !member.IsLearner);
        if (voters < profile.MinimumVotingMembers)
        {
            throw Unsupported(
                $"The etcd cluster has {voters} voting members, and the profile '{profile.Name}' needs {profile.MinimumVotingMembers} or more."
            );
        }
    }

    /// <summary>
    /// Runs the probe: refuses what the provider can't use, and writes and deletes a key and grants and revokes a
    /// lease to prove the user may.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the probe.</param>
    /// <returns>A task that completes when the cluster and the user are usable.</returns>
    /// <exception cref="CoordinationException">
    /// The probe refused the deployment, or etcd could not be reached or failed.
    /// </exception>
    public async ValueTask RunAsync(CancellationToken cancellationToken)
    {
        if (Server.ClientHasTimeout)
        {
            throw Unsupported(ClientTimeoutMessage);
        }

        await Server.AuthenticateAsync(cancellationToken).ConfigureAwait(false);

        var status = await ReadStatusAsync(cancellationToken).ConfigureAwait(false);
        CheckStatus(status);

        var members = await Server.MemberListAsync(cancellationToken).ConfigureAwait(false);
        CheckMembers(members, Profile);

        await WriteAndDeleteKeyAsync(cancellationToken).ConfigureAwait(false);

        var lease = await Leases
            .GrantAsync(ProbeLeaseSeconds, cancellationToken)
            .ConfigureAwait(false);
        await Leases.RevokeAsync(lease.Id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the exception that refuses a deployment.
    /// </summary>
    /// <param name="message">The reason the probe refuses.</param>
    /// <returns>The exception, whose code is <c>unsupported</c> and whose outcome is known.</returns>
    private static CoordinationException Unsupported(string message) =>
        new(CoordinationErrorCodes.Unsupported, false, message);

    /// <summary>
    /// Reads the status of the member at the current endpoint, which is the probe's first request when the provider
    /// has no user.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The status.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed; a refusal of a request without a user is access-denied, since etcd answers 400 to it.
    /// </exception>
    private async ValueTask<EtcdStatusResponse> ReadStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Server.StatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (CoordinationException exception)
            when (!Server.HasUser && exception.Code == CoordinationErrorCodes.LimitExceeded)
        {
            throw new CoordinationException(
                CoordinationErrorCodes.AccessDenied,
                false,
                UserRequiredMessage,
                exception
            );
        }
    }

    /// <summary>
    /// Writes a key under the probe's prefix, and deletes it.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the calls.</param>
    /// <returns>A task that completes when the key is deleted.</returns>
    /// <exception cref="CoordinationException">A request failed.</exception>
    private async ValueTask WriteAndDeleteKeyAsync(CancellationToken cancellationToken)
    {
        var token = Tokens.NextProbeToken();
        var key = Keys.ForProbe(token);
        var put = new EtcdPutRequest { Key = key, Value = [1] };
        var delete = new EtcdDeleteRangeRequest { Key = key };

        await Server.PutAsync(put, cancellationToken).ConfigureAwait(false);
        await Server.DeleteRangeAsync(delete, cancellationToken).ConfigureAwait(false);
    }
}
