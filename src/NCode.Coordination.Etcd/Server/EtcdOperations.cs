// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The requests that the seam sends to etcd's JSON gateway, each described once.
/// </summary>
// ADR-1047 rules 3 and 5.
internal static class EtcdOperations
{
    /// <summary>
    /// The path of a watch, relative to the endpoint, whose answer is a stream that the seam reads itself.
    /// </summary>
    public const string WatchPath = "v3/watch";

    /// <summary>
    /// Gets the read of a key or a range of keys.
    /// </summary>
    public static EtcdOperation<EtcdRangeRequest, EtcdRangeResponse> Range { get; } =
        new()
        {
            Path = "v3/kv/range",
            RequestInfo = EtcdJsonContext.Default.EtcdRangeRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdRangeResponse,
            Write = false,
            Measure = EtcdRequestSize.Of,
            NamesLease = static _ => false,
        };

    /// <summary>
    /// Gets the write of a key, which names a lease when it attaches the key to one.
    /// </summary>
    public static EtcdOperation<EtcdPutRequest, EtcdPutResponse> Put { get; } =
        new()
        {
            Path = "v3/kv/put",
            RequestInfo = EtcdJsonContext.Default.EtcdPutRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdPutResponse,
            Write = true,
            Measure = EtcdRequestSize.Of,
            NamesLease = EtcdLeaseUse.Names,
        };

    /// <summary>
    /// Gets the delete of a key or a range of keys.
    /// </summary>
    public static EtcdOperation<
        EtcdDeleteRangeRequest,
        EtcdDeleteRangeResponse
    > DeleteRange { get; } =
        new()
        {
            Path = "v3/kv/deleterange",
            RequestInfo = EtcdJsonContext.Default.EtcdDeleteRangeRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdDeleteRangeResponse,
            Write = true,
            Measure = EtcdRequestSize.Of,
            NamesLease = static _ => false,
        };

    /// <summary>
    /// Gets the transaction, which names a lease when one of its puts attaches a key to one.
    /// </summary>
    public static EtcdOperation<EtcdTxnRequest, EtcdTxnResponse> Txn { get; } =
        new()
        {
            Path = "v3/kv/txn",
            RequestInfo = EtcdJsonContext.Default.EtcdTxnRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdTxnResponse,
            Write = true,
            Measure = EtcdRequestSize.Of,
            NamesLease = EtcdLeaseUse.Names,
        };

    /// <summary>
    /// Gets the transaction that only reads, with ranges in its branches and no write, so a failure after it was sent
    /// leaves nothing in doubt.
    /// </summary>
    public static EtcdOperation<EtcdTxnRequest, EtcdTxnResponse> ReadTxn { get; } =
        new()
        {
            Path = "v3/kv/txn",
            RequestInfo = EtcdJsonContext.Default.EtcdTxnRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdTxnResponse,
            Write = false,
            Measure = EtcdRequestSize.Of,
            NamesLease = static _ => false,
        };

    /// <summary>
    /// Gets the grant of a lease, which names none.
    /// </summary>
    public static EtcdOperation<EtcdLeaseRequest, EtcdLeaseResponse> LeaseGrant { get; } =
        new()
        {
            Path = "v3/lease/grant",
            RequestInfo = EtcdJsonContext.Default.EtcdLeaseRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdLeaseResponse,
            Write = true,
            Measure = static _ => 0,
            NamesLease = static _ => false,
        };

    /// <summary>
    /// Gets the revocation of a lease.
    /// </summary>
    public static EtcdOperation<EtcdLeaseRequest, EtcdLeaseResponse> LeaseRevoke { get; } =
        new()
        {
            Path = "v3/lease/revoke",
            RequestInfo = EtcdJsonContext.Default.EtcdLeaseRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdLeaseResponse,
            Write = true,
            Measure = static _ => 0,
            NamesLease = static _ => true,
        };

    /// <summary>
    /// Gets the renewal of a lease.
    /// </summary>
    public static EtcdOperation<
        EtcdLeaseRequest,
        EtcdLeaseKeepAliveResponse
    > LeaseKeepAlive { get; } =
        new()
        {
            Path = "v3/lease/keepalive",
            RequestInfo = EtcdJsonContext.Default.EtcdLeaseRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdLeaseKeepAliveResponse,
            Write = true,
            Measure = static _ => 0,
            NamesLease = static _ => true,
        };

    /// <summary>
    /// Gets the read of the time to live of a lease.
    /// </summary>
    public static EtcdOperation<EtcdLeaseRequest, EtcdLeaseResponse> LeaseTimeToLive { get; } =
        new()
        {
            Path = "v3/lease/timetolive",
            RequestInfo = EtcdJsonContext.Default.EtcdLeaseRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdLeaseResponse,
            Write = false,
            Measure = static _ => 0,
            NamesLease = static _ => true,
        };

    /// <summary>
    /// Gets the read of the status of the member at the current endpoint.
    /// </summary>
    public static EtcdOperation<EtcdStatusRequest, EtcdStatusResponse> Status { get; } =
        new()
        {
            Path = "v3/maintenance/status",
            RequestInfo = EtcdJsonContext.Default.EtcdStatusRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdStatusResponse,
            Write = false,
            Measure = static _ => 0,
            NamesLease = static _ => false,
        };

    /// <summary>
    /// Gets the read of the members of the cluster.
    /// </summary>
    public static EtcdOperation<EtcdMemberListRequest, EtcdMemberListResponse> MemberList { get; } =
        new()
        {
            Path = "v3/cluster/member/list",
            RequestInfo = EtcdJsonContext.Default.EtcdMemberListRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdMemberListResponse,
            Write = false,
            Measure = static _ => 0,
            NamesLease = static _ => false,
        };

    /// <summary>
    /// Gets the authentication of the user, which asks for a token.
    /// </summary>
    public static EtcdOperation<
        EtcdAuthenticateRequest,
        EtcdAuthenticateResponse
    > Authenticate { get; } =
        new()
        {
            Path = "v3/auth/authenticate",
            RequestInfo = EtcdJsonContext.Default.EtcdAuthenticateRequest,
            ResponseInfo = EtcdJsonContext.Default.EtcdAuthenticateResponse,
            Write = false,
            Measure = static _ => 0,
            NamesLease = static _ => false,
        };
}
