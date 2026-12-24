// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Leases;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Values;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Sets;

/// <summary>
/// The sets of the etcd provider: each member is one key under the set's name, attached to a lease that lasts its time
/// to live.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="leases">The lease layer over the seam.</param>
/// <param name="keys">The key encoding under the provider's prefix.</param>
/// <param name="conflicts">The loop that repeats an attempt that another writer's change stopped.</param>
/// <exception cref="ArgumentNullException">The server, the leases, the keys or the conflicts are null.</exception>
// ADR-1015 rule 2, ADR-1048 rules 1, 4 and 9, and ADR-1063.
internal class EtcdSetService(
    EtcdServer server,
    EtcdLeases leases,
    EtcdKeys keys,
    EtcdConflicts conflicts
) : ISetService
{
    /// <summary>
    /// The message of the failure when etcd answers the count of a set's members without the revision it read at.
    /// </summary>
    public const string MissingRevisionMessage =
        "The etcd server answered the count of a set's members without the revision it read at.";

    /// <summary>
    /// Gets the message of the failure when a set would hold more members than the limit.
    /// </summary>
    public static string FullMessage { get; } =
        $"A set holds at most {CoordinationLimits.MaxSetMembers} live members.";

    /// <summary>
    /// Builds the transaction that replaces a member only while the member is present.
    /// </summary>
    /// <param name="name">The etcd key of the member.</param>
    /// <param name="put">The put that replaces the member.</param>
    /// <returns>The transaction, which holds only while the member's key is present.</returns>
    private static EtcdTxnRequest ReplaceIfPresent(byte[] name, EtcdPutRequest put)
    {
        return new EtcdTxnRequest
        {
            Compare = [EtcdCompares.Present(name)],
            Success = [new EtcdRequestOp { RequestPut = put }],
        };
    }

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the lease layer over the seam.
    /// </summary>
    private EtcdLeases Leases { get; } = leases ?? throw new ArgumentNullException(nameof(leases));

    /// <summary>
    /// Gets the key encoding under the provider's prefix.
    /// </summary>
    private EtcdKeys Keys { get; } = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <summary>
    /// Gets the loop that repeats an attempt that another writer's change stopped.
    /// </summary>
    private EtcdConflicts Conflicts { get; } =
        conflicts ?? throw new ArgumentNullException(nameof(conflicts));

    /// <inheritdoc />
    /// <remarks>
    /// The operation counts the members, then writes the member in one transaction that holds only while no member
    /// was created since the count, and repeats while one was. A write to a member that is present, a removal or an
    /// expiry since the count doesn't make it repeat, since none raises the count. A set that holds the most members
    /// takes only a member that is present, and fails as <c>limit-exceeded</c> for another, not applied.
    /// </remarks>
    public async ValueTask<bool> AddAsync(
        CoordinationKey key,
        KeySegment member,
        TimeToLive timeToLive,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(timeToLive);
        EtcdCall.Check(options, cancellationToken);

        var start = Keys.ForOwnKeys(key, EtcdKeys.Sets);
        var name = Keys.ForOwnKey(key, EtcdKeys.Sets, member);
        var value = EtcdStates.Write(key, member: member);

        return await Conflicts
            .RunAsync(
                token => AddOnceAsync(start, name, value, timeToLive, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one delete of the member's key.
    /// </remarks>
    public async ValueTask<bool> RemoveAsync(
        CoordinationKey key,
        KeySegment member,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(member);
        EtcdCall.Check(options, cancellationToken);

        var name = Keys.ForOwnKey(key, EtcdKeys.Sets, member);
        var request = new EtcdDeleteRangeRequest { Key = name };
        var response = await Server
            .DeleteRangeAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return response.Deleted > 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one range of the set's members, which it reads from their values.
    /// </remarks>
    public async ValueTask<ImmutableArray<KeySegment>> ListAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var start = Keys.ForOwnKeys(key, EtcdKeys.Sets);
        var end = EtcdKeys.RangeEnd(start);
        var request = new EtcdRangeRequest { Key = start, RangeEnd = end };
        var range = await Server.RangeAsync(request, cancellationToken).ConfigureAwait(false);

        var members = ImmutableArray.CreateBuilder<KeySegment>(range.Kvs.Length);
        foreach (var stored in range.Kvs)
        {
            var member = EtcdStates.ReadMember(stored.Value);
            members.Add(member);
        }

        return members.MoveToImmutable();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The operation is one delete of the range of the set's members.
    /// </remarks>
    public async ValueTask ClearAsync(
        CoordinationKey key,
        OperationOptions? options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        EtcdCall.Check(options, cancellationToken);

        var start = Keys.ForOwnKeys(key, EtcdKeys.Sets);
        var end = EtcdKeys.RangeEnd(start);

        var request = new EtcdDeleteRangeRequest { Key = start, RangeEnd = end };

        await Server.DeleteRangeAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes one attempt to add a member to a set.
    /// </summary>
    /// <param name="start">The start of the names of the set's members.</param>
    /// <param name="name">The etcd key of the member.</param>
    /// <param name="value">The value of the member's key.</param>
    /// <param name="timeToLive">How long the member stays in the set.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>Whether the write held, and whether the member was absent.</returns>
    /// <exception cref="CoordinationException">
    /// The request failed, or the set holds the most members and the member is absent.
    /// </exception>
    private async ValueTask<(bool Done, bool Added)> AddOnceAsync(
        byte[] start,
        byte[] name,
        byte[] value,
        TimeToLive timeToLive,
        CancellationToken cancellationToken
    )
    {
        var end = EtcdKeys.RangeEnd(start);
        var countRequest = new EtcdRangeRequest
        {
            Key = start,
            RangeEnd = end,
            CountOnly = true,
        };
        var count = await Server.RangeAsync(countRequest, cancellationToken).ConfigureAwait(false);
        var revision = count.Header?.Revision
            ?? throw new CoordinationException(
                CoordinationErrorCodes.Unavailable,
                outcomeUnknown: false,
                MissingRevisionMessage
            );

        if (count.Count >= CoordinationLimits.MaxSetMembers)
        {
            var replaced = await Leases
                .AttachAsync(
                    timeToLive,
                    (lease, token) => ReplaceAsync(name, value, lease, token),
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (replaced)
            {
                return (true, false);
            }

            throw new CoordinationException(
                CoordinationErrorCodes.LimitExceeded,
                outcomeUnknown: false,
                FullMessage
            );
        }

        return await Leases
            .AttachAsync(
                timeToLive,
                (lease, token) =>
                    AddWhileUnchangedAsync(start, end, revision, name, value, lease, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Replaces a member that is present, on a lease.
    /// </summary>
    /// <param name="name">The etcd key of the member.</param>
    /// <param name="value">The value of the member's key.</param>
    /// <param name="lease">The ID of the lease that the key is attached to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>True when the member was present and is replaced; false when it is absent.</returns>
    private async ValueTask<bool> ReplaceAsync(
        byte[] name,
        byte[] value,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var put = new EtcdPutRequest
        {
            Key = name,
            Value = value,
            Lease = lease,
        };
        var request = ReplaceIfPresent(name, put);

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);

        return response.Succeeded;
    }

    /// <summary>
    /// Writes a member, on a lease, while no member of the set was created since a revision.
    /// </summary>
    /// <param name="start">The start of the names of the set's members.</param>
    /// <param name="end">The end of the names of the set's members, exclusive.</param>
    /// <param name="revision">The revision of the count of the members.</param>
    /// <param name="name">The etcd key of the member.</param>
    /// <param name="value">The value of the member's key.</param>
    /// <param name="lease">The ID of the lease that the key is attached to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>
    /// Whether the write held, and whether the member was absent. The write doesn't hold when a member was created
    /// since the revision, unless the member is present, which the transaction then replaces.
    /// </returns>
    private async ValueTask<(bool Done, bool Added)> AddWhileUnchangedAsync(
        byte[] start,
        byte[] end,
        long revision,
        byte[] name,
        byte[] value,
        long lease,
        CancellationToken cancellationToken
    )
    {
        var put = new EtcdPutRequest
        {
            Key = name,
            Value = value,
            Lease = lease,
        };
        var replace = ReplaceIfPresent(name, put);
        var request = new EtcdTxnRequest
        {
            Compare =
            [
                EtcdCompares.Absent(name),
                EtcdCompares.NoneCreatedSince(start, end, revision),
            ],
            Success = [new EtcdRequestOp { RequestPut = put }],
            Failure = [new EtcdRequestOp { RequestTxn = replace }],
        };

        var response = await Server.TxnAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Succeeded)
        {
            return (true, true);
        }

        if (response.Responses is [{ ResponseTxn.Succeeded: true }])
        {
            return (true, false);
        }

        return (false, false);
    }
}
