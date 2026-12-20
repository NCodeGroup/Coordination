// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdOperationsTests
{
    #region Range Property Tests

    [Fact]
    public void Range_Always_IsAReadThatNamesNoLease()
    {
        var operation = EtcdOperations.Range;
        var request = new EtcdRangeRequest { Key = new byte[3], RangeEnd = new byte[4] };

        var measured = operation.Measure(request);
        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/kv/range", operation.Path);
        Assert.False(operation.Write);
        Assert.Equal(7, measured);
        Assert.False(namesLease);
    }

    #endregion

    #region Put Property Tests

    [Fact]
    public void Put_WithoutALease_IsAWriteThatNamesNoLease()
    {
        var operation = EtcdOperations.Put;
        var request = new EtcdPutRequest { Key = new byte[3], Value = new byte[10] };

        var measured = operation.Measure(request);
        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/kv/put", operation.Path);
        Assert.True(operation.Write);
        Assert.Equal(13, measured);
        Assert.False(namesLease);
    }

    [Fact]
    public void Put_WithALease_NamesTheLease()
    {
        var request = new EtcdPutRequest { Key = new byte[3], Lease = 7 };

        var namesLease = EtcdOperations.Put.NamesLease(request);

        Assert.True(namesLease);
    }

    #endregion

    #region DeleteRange Property Tests

    [Fact]
    public void DeleteRange_Always_IsAWriteThatNamesNoLease()
    {
        var operation = EtcdOperations.DeleteRange;
        var request = new EtcdDeleteRangeRequest { Key = new byte[2] };

        var measured = operation.Measure(request);
        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/kv/deleterange", operation.Path);
        Assert.True(operation.Write);
        Assert.Equal(2, measured);
        Assert.False(namesLease);
    }

    #endregion

    #region Txn Property Tests

    [Fact]
    public void Txn_WithoutALease_IsAWriteThatNamesNoLease()
    {
        var operation = EtcdOperations.Txn;
        var put = new EtcdPutRequest { Key = new byte[4] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestPut = put }] };

        var measured = operation.Measure(request);
        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/kv/txn", operation.Path);
        Assert.True(operation.Write);
        Assert.Equal(4, measured);
        Assert.False(namesLease);
    }

    [Fact]
    public void Txn_WithAPutWithALeaseInANestedFailureBranch_NamesTheLease()
    {
        var put = new EtcdPutRequest { Key = new byte[4], Lease = 7 };
        var inner = new EtcdTxnRequest { Failure = [new EtcdRequestOp { RequestPut = put }] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestTxn = inner }] };

        var namesLease = EtcdOperations.Txn.NamesLease(request);

        Assert.True(namesLease);
    }

    #endregion

    #region LeaseGrant Property Tests

    [Fact]
    public void LeaseGrant_Always_IsAWriteThatNamesNoLease()
    {
        var operation = EtcdOperations.LeaseGrant;
        var request = new EtcdLeaseRequest { Ttl = 2 };

        var measured = operation.Measure(request);
        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/lease/grant", operation.Path);
        Assert.True(operation.Write);
        Assert.Equal(0, measured);
        Assert.False(namesLease);
    }

    #endregion

    #region LeaseRevoke Property Tests

    [Fact]
    public void LeaseRevoke_Always_IsAWriteThatNamesALease()
    {
        var operation = EtcdOperations.LeaseRevoke;
        var request = new EtcdLeaseRequest { Id = 7 };

        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/lease/revoke", operation.Path);
        Assert.True(operation.Write);
        Assert.True(namesLease);
    }

    #endregion

    #region LeaseKeepAlive Property Tests

    [Fact]
    public void LeaseKeepAlive_Always_IsAWriteThatNamesALease()
    {
        var operation = EtcdOperations.LeaseKeepAlive;
        var request = new EtcdLeaseRequest { Id = 7 };

        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/lease/keepalive", operation.Path);
        Assert.True(operation.Write);
        Assert.True(namesLease);
    }

    #endregion

    #region LeaseTimeToLive Property Tests

    [Fact]
    public void LeaseTimeToLive_Always_IsAReadThatNamesALease()
    {
        var operation = EtcdOperations.LeaseTimeToLive;
        var request = new EtcdLeaseRequest { Id = 7 };

        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/lease/timetolive", operation.Path);
        Assert.False(operation.Write);
        Assert.True(namesLease);
    }

    #endregion

    #region Status Property Tests

    [Fact]
    public void Status_Always_IsAReadThatNamesNoLease()
    {
        var operation = EtcdOperations.Status;
        var request = new EtcdStatusRequest();

        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/maintenance/status", operation.Path);
        Assert.False(operation.Write);
        Assert.False(namesLease);
    }

    #endregion

    #region MemberList Property Tests

    [Fact]
    public void MemberList_Always_IsAReadThatNamesNoLease()
    {
        var operation = EtcdOperations.MemberList;
        var request = new EtcdMemberListRequest { Linearizable = true };

        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/cluster/member/list", operation.Path);
        Assert.False(operation.Write);
        Assert.False(namesLease);
    }

    #endregion

    #region Authenticate Property Tests

    [Fact]
    public void Authenticate_Always_IsAReadThatNamesNoLease()
    {
        var operation = EtcdOperations.Authenticate;
        var request = new EtcdAuthenticateRequest { Name = "u", Password = "p" };

        var namesLease = operation.NamesLease(request);

        Assert.Equal("v3/auth/authenticate", operation.Path);
        Assert.False(operation.Write);
        Assert.False(namesLease);
    }

    #endregion
}
