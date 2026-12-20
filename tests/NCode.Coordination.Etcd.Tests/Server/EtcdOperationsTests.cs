// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdOperationsTests
{
    #region Range Property Tests

    [Fact]
    public void Range_Always_PostsToTheRangePath()
    {
        Assert.Equal("v3/kv/range", EtcdOperations.Range.Path);
    }

    [Fact]
    public void Range_Always_IsARead()
    {
        Assert.False(EtcdOperations.Range.Write);
    }

    [Fact]
    public void Range_KeyAndRangeEnd_MeasuresBoth()
    {
        var request = new EtcdRangeRequest { Key = new byte[3], RangeEnd = new byte[4] };

        var measured = EtcdOperations.Range.Measure(request);

        Assert.Equal(7, measured);
    }

    [Fact]
    public void Range_Always_NamesNoLease()
    {
        var request = new EtcdRangeRequest { Key = new byte[3] };

        var namesLease = EtcdOperations.Range.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion

    #region Put Property Tests

    [Fact]
    public void Put_Always_PostsToThePutPath()
    {
        Assert.Equal("v3/kv/put", EtcdOperations.Put.Path);
    }

    [Fact]
    public void Put_Always_IsAWrite()
    {
        Assert.True(EtcdOperations.Put.Write);
    }

    [Fact]
    public void Put_KeyAndValue_MeasuresBoth()
    {
        var request = new EtcdPutRequest { Key = new byte[3], Value = new byte[10] };

        var measured = EtcdOperations.Put.Measure(request);

        Assert.Equal(13, measured);
    }

    [Fact]
    public void Put_WithoutALease_NamesNoLease()
    {
        var request = new EtcdPutRequest { Key = new byte[3], Value = new byte[10] };

        var namesLease = EtcdOperations.Put.NamesLease(request);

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
    public void DeleteRange_Always_PostsToTheDeleteRangePath()
    {
        Assert.Equal("v3/kv/deleterange", EtcdOperations.DeleteRange.Path);
    }

    [Fact]
    public void DeleteRange_Always_IsAWrite()
    {
        Assert.True(EtcdOperations.DeleteRange.Write);
    }

    [Fact]
    public void DeleteRange_Key_MeasuresIt()
    {
        var request = new EtcdDeleteRangeRequest { Key = new byte[2] };

        var measured = EtcdOperations.DeleteRange.Measure(request);

        Assert.Equal(2, measured);
    }

    [Fact]
    public void DeleteRange_Always_NamesNoLease()
    {
        var request = new EtcdDeleteRangeRequest { Key = new byte[2] };

        var namesLease = EtcdOperations.DeleteRange.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion

    #region Txn Property Tests

    [Fact]
    public void Txn_Always_PostsToTheTxnPath()
    {
        Assert.Equal("v3/kv/txn", EtcdOperations.Txn.Path);
    }

    [Fact]
    public void Txn_Always_IsAWrite()
    {
        Assert.True(EtcdOperations.Txn.Write);
    }

    [Fact]
    public void Txn_PutOfAKey_MeasuresTheKey()
    {
        var put = new EtcdPutRequest { Key = new byte[4] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestPut = put }] };

        var measured = EtcdOperations.Txn.Measure(request);

        Assert.Equal(4, measured);
    }

    [Fact]
    public void Txn_WithoutALease_NamesNoLease()
    {
        var put = new EtcdPutRequest { Key = new byte[4] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestPut = put }] };

        var namesLease = EtcdOperations.Txn.NamesLease(request);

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

    #region ReadTxn Property Tests

    [Fact]
    public void ReadTxn_Always_PostsToTheTxnPath()
    {
        Assert.Equal("v3/kv/txn", EtcdOperations.ReadTxn.Path);
    }

    [Fact]
    public void ReadTxn_Always_IsARead()
    {
        Assert.False(EtcdOperations.ReadTxn.Write);
    }

    [Fact]
    public void ReadTxn_RangeOfAKey_MeasuresTheKey()
    {
        var range = new EtcdRangeRequest { Key = new byte[3] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestRange = range }] };

        var measured = EtcdOperations.ReadTxn.Measure(request);

        Assert.Equal(3, measured);
    }

    [Fact]
    public void ReadTxn_Always_NamesNoLease()
    {
        var range = new EtcdRangeRequest { Key = new byte[3] };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestRange = range }] };

        var namesLease = EtcdOperations.ReadTxn.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion

    #region LeaseGrant Property Tests

    [Fact]
    public void LeaseGrant_Always_PostsToTheGrantPath()
    {
        Assert.Equal("v3/lease/grant", EtcdOperations.LeaseGrant.Path);
    }

    [Fact]
    public void LeaseGrant_Always_IsAWrite()
    {
        Assert.True(EtcdOperations.LeaseGrant.Write);
    }

    [Fact]
    public void LeaseGrant_Always_MeasuresNothing()
    {
        var request = new EtcdLeaseRequest { Ttl = 2 };

        var measured = EtcdOperations.LeaseGrant.Measure(request);

        Assert.Equal(0, measured);
    }

    [Fact]
    public void LeaseGrant_Always_NamesNoLease()
    {
        var request = new EtcdLeaseRequest { Ttl = 2 };

        var namesLease = EtcdOperations.LeaseGrant.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion

    #region LeaseRevoke Property Tests

    [Fact]
    public void LeaseRevoke_Always_PostsToTheRevokePath()
    {
        Assert.Equal("v3/lease/revoke", EtcdOperations.LeaseRevoke.Path);
    }

    [Fact]
    public void LeaseRevoke_Always_IsAWrite()
    {
        Assert.True(EtcdOperations.LeaseRevoke.Write);
    }

    [Fact]
    public void LeaseRevoke_Always_NamesALease()
    {
        var request = new EtcdLeaseRequest { Id = 7 };

        var namesLease = EtcdOperations.LeaseRevoke.NamesLease(request);

        Assert.True(namesLease);
    }

    #endregion

    #region LeaseKeepAlive Property Tests

    [Fact]
    public void LeaseKeepAlive_Always_PostsToTheKeepAlivePath()
    {
        Assert.Equal("v3/lease/keepalive", EtcdOperations.LeaseKeepAlive.Path);
    }

    [Fact]
    public void LeaseKeepAlive_Always_IsAWrite()
    {
        Assert.True(EtcdOperations.LeaseKeepAlive.Write);
    }

    [Fact]
    public void LeaseKeepAlive_Always_NamesALease()
    {
        var request = new EtcdLeaseRequest { Id = 7 };

        var namesLease = EtcdOperations.LeaseKeepAlive.NamesLease(request);

        Assert.True(namesLease);
    }

    #endregion

    #region LeaseTimeToLive Property Tests

    [Fact]
    public void LeaseTimeToLive_Always_PostsToTheTimeToLivePath()
    {
        Assert.Equal("v3/lease/timetolive", EtcdOperations.LeaseTimeToLive.Path);
    }

    [Fact]
    public void LeaseTimeToLive_Always_IsARead()
    {
        Assert.False(EtcdOperations.LeaseTimeToLive.Write);
    }

    [Fact]
    public void LeaseTimeToLive_Always_NamesALease()
    {
        var request = new EtcdLeaseRequest { Id = 7 };

        var namesLease = EtcdOperations.LeaseTimeToLive.NamesLease(request);

        Assert.True(namesLease);
    }

    #endregion

    #region Status Property Tests

    [Fact]
    public void Status_Always_PostsToTheStatusPath()
    {
        Assert.Equal("v3/maintenance/status", EtcdOperations.Status.Path);
    }

    [Fact]
    public void Status_Always_IsARead()
    {
        Assert.False(EtcdOperations.Status.Write);
    }

    [Fact]
    public void Status_Always_NamesNoLease()
    {
        var request = new EtcdStatusRequest();

        var namesLease = EtcdOperations.Status.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion

    #region MemberList Property Tests

    [Fact]
    public void MemberList_Always_PostsToTheMemberListPath()
    {
        Assert.Equal("v3/cluster/member/list", EtcdOperations.MemberList.Path);
    }

    [Fact]
    public void MemberList_Always_IsARead()
    {
        Assert.False(EtcdOperations.MemberList.Write);
    }

    [Fact]
    public void MemberList_Always_NamesNoLease()
    {
        var request = new EtcdMemberListRequest { Linearizable = true };

        var namesLease = EtcdOperations.MemberList.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion

    #region Authenticate Property Tests

    [Fact]
    public void Authenticate_Always_PostsToTheAuthenticatePath()
    {
        Assert.Equal("v3/auth/authenticate", EtcdOperations.Authenticate.Path);
    }

    [Fact]
    public void Authenticate_Always_IsARead()
    {
        Assert.False(EtcdOperations.Authenticate.Write);
    }

    [Fact]
    public void Authenticate_Always_NamesNoLease()
    {
        var request = new EtcdAuthenticateRequest { Name = "u", Password = "p" };

        var namesLease = EtcdOperations.Authenticate.NamesLease(request);

        Assert.False(namesLease);
    }

    #endregion
}
