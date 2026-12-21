// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Records.Tests;

public sealed class EtcdRecordRequestsTests
{
    private static Keyspace Keyspace { get; } = new("prod");

    private static byte[] Name { get; } = "p/prod/_r/tcfg/"u8.ToArray();

    #region Absent Tests

    [Fact]
    public void Absent_Always_ComparesTheCreationRevisionWithZero()
    {
        var compare = EtcdRecordRequests.Absent(Name);

        Assert.Equal(EtcdCompare.Results.Equal, compare.Result);
        Assert.Equal(EtcdCompare.Targets.Create, compare.Target);
        Assert.Equal(Name, compare.Key);
        Assert.Equal(0, compare.CreateRevision);
    }

    #endregion

    #region RevisionEquals Tests

    [Fact]
    public void RevisionEquals_Always_ComparesTheModificationRevision()
    {
        var compare = EtcdRecordRequests.RevisionEquals(Name, 12);

        Assert.Equal(EtcdCompare.Results.Equal, compare.Result);
        Assert.Equal(EtcdCompare.Targets.Mod, compare.Target);
        Assert.Equal(Name, compare.Key);
        Assert.Equal(12, compare.ModRevision);
    }

    #endregion

    #region ValueEquals Tests

    [Fact]
    public void ValueEquals_Always_ComparesTheValueWithTheEnvelope()
    {
        byte[] envelope = [1, 2, 3];

        var compare = EtcdRecordRequests.ValueEquals(Name, envelope);

        Assert.Equal(EtcdCompare.Results.Equal, compare.Result);
        Assert.Equal(EtcdCompare.Targets.Value, compare.Target);
        Assert.Equal(Name, compare.Key);
        Assert.Equal(envelope, compare.Value);
    }

    #endregion

    #region Put Tests

    [Fact]
    public void Put_Always_PutsTheEnvelopeWithTheLease()
    {
        byte[] envelope = [1, 2, 3];

        var operation = EtcdRecordRequests.Put(Name, envelope, 77);

        var put = Assert.IsType<EtcdPutRequest>(operation.RequestPut);
        Assert.Equal(Name, put.Key);
        Assert.Equal(envelope, put.Value);
        Assert.Equal(77, put.Lease);
        Assert.Null(operation.RequestRange);
        Assert.Null(operation.RequestDeleteRange);
    }

    #endregion

    #region Delete Tests

    [Fact]
    public void Delete_Always_DeletesTheKey()
    {
        var operation = EtcdRecordRequests.Delete(Name);

        var delete = Assert.IsType<EtcdDeleteRangeRequest>(operation.RequestDeleteRange);
        Assert.Equal(Name, delete.Key);
        Assert.Null(delete.RangeEnd);
        Assert.Null(operation.RequestPut);
        Assert.Null(operation.RequestRange);
    }

    #endregion

    #region Range Tests

    [Fact]
    public void Range_Always_ReadsTheKey()
    {
        var operation = EtcdRecordRequests.Range(Name);

        var range = Assert.IsType<EtcdRangeRequest>(operation.RequestRange);
        Assert.Equal(Name, range.Key);
        Assert.Null(range.RangeEnd);
        Assert.Null(operation.RequestPut);
        Assert.Null(operation.RequestDeleteRange);
    }

    #endregion

    #region RevisionOf Tests

    [Fact]
    public void RevisionOf_AHeaderWithARevision_ReturnsIt()
    {
        var header = new EtcdResponseHeader { Revision = 42 };

        var revision = EtcdRecordRequests.RevisionOf(header, true);

        Assert.Equal(42, revision.Value);
    }

    [Fact]
    public void RevisionOf_NoHeaderOfAWrite_IsUnavailableAndUnknown()
    {
        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.RevisionOf(null, true)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.NoRevisionMessage, exception.Message);
    }

    #endregion

    #region FailureRangeOf Tests

    [Fact]
    public void FailureRangeOf_OneRange_ReturnsIt()
    {
        var range = new EtcdRangeResponse { Count = 1 };
        var response = new EtcdTxnResponse
        {
            Responses = [new EtcdResponseOp { ResponseRange = range }],
        };

        var result = EtcdRecordRequests.FailureRangeOf(response);

        Assert.Same(range, result);
    }

    [Fact]
    public void FailureRangeOf_NoRange_IsUnavailableAndKnown()
    {
        var response = new EtcdTxnResponse();

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.FailureRangeOf(response)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.NoFailureRangeMessage, exception.Message);
    }

    #endregion

    #region FailureRangesOf Tests

    [Fact]
    public void FailureRangesOf_TwoRanges_ReturnsThemInOrder()
    {
        var first = new EtcdRangeResponse { Count = 1 };
        var second = new EtcdRangeResponse { Count = 2 };
        var response = new EtcdTxnResponse
        {
            Responses =
            [
                new EtcdResponseOp { ResponseRange = first },
                new EtcdResponseOp { ResponseRange = second },
            ],
        };

        var ranges = EtcdRecordRequests.FailureRangesOf(response, 2);

        Assert.Equal(2, ranges.Length);
        Assert.Same(first, ranges[0]);
        Assert.Same(second, ranges[1]);
    }

    [Fact]
    public void FailureRangesOf_AnotherNumberOfResults_IsUnavailableAndKnown()
    {
        var range = new EtcdRangeResponse { Count = 1 };
        var response = new EtcdTxnResponse
        {
            Responses = [new EtcdResponseOp { ResponseRange = range }],
        };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.FailureRangesOf(response, 2)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.NoFailureRangeMessage, exception.Message);
    }

    [Fact]
    public void FailureRangesOf_AResultThatIsNoRange_IsUnavailableAndKnown()
    {
        var range = new EtcdRangeResponse { Count = 1 };
        var put = new EtcdPutResponse();
        var response = new EtcdTxnResponse
        {
            Responses =
            [
                new EtcdResponseOp { ResponseRange = range },
                new EtcdResponseOp { ResponsePut = put },
            ],
        };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.FailureRangesOf(response, 2)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
    }

    [Fact]
    public void FailureRangesOf_NullResponse_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRecordRequests.FailureRangesOf(null!, 2)
        );

        Assert.Equal("response", exception.ParamName);
    }

    #endregion

    #region ReadRecord Tests

    [Fact]
    public void ReadRecord_NotAnEnvelopeOfAWrite_IsUnavailableAndUnknown()
    {
        var key = Keyspace.CreateKey("cfg");
        var keyValue = new EtcdKeyValue { Value = "x"u8.ToArray(), ModRevision = 5 };

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.ReadRecord(key, keyValue, true)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.True(exception.OutcomeUnknown);
        Assert.IsType<FormatException>(exception.InnerException);
    }

    #endregion

    #region ReadListed Tests

    [Fact]
    public void ReadListed_AnEnvelopeUnderThePrefix_GivesTheRecord()
    {
        var key = Keyspace.CreateKey("cfg");
        byte[] value = [7, 8];
        var keyValue = new EtcdKeyValue
        {
            Key = Name,
            Value = EtcdRecordEnvelope.Write(key, value),
            ModRevision = 9,
        };
        var prefix = "p/prod/_r/"u8.ToArray();

        var record = EtcdRecordRequests.ReadListed(Keyspace, prefix, keyValue);
        var actualValue = record.Value.ToArray();

        Assert.Equal(key, record.Key);
        Assert.Equal(value, actualValue);
        Assert.Equal(9, record.Revision.Value);
    }

    [Fact]
    public void ReadListed_AKeyOutsideThePrefix_IsUnavailableAndKnown()
    {
        var key = Keyspace.CreateKey("cfg");
        var keyValue = new EtcdKeyValue
        {
            Key = "p/prod/_r/tother/"u8.ToArray(),
            Value = EtcdRecordEnvelope.Write(key, (byte[])[1]),
            ModRevision = 9,
        };
        var prefix = "p/prod/_r/tcfg/"u8.ToArray();

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.ReadListed(Keyspace, prefix, keyValue)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(EtcdRecordRequests.OutsideRangeMessage, exception.Message);
    }

    [Fact]
    public void ReadListed_AKeyOfAPartitionDepth_GivesTheRecordAtThatDepth()
    {
        var key = Keyspace.CreateKey("cfg", "a") with { PartitionDepth = 1 };
        var envelope = EtcdRecordEnvelope.Write(key, (byte[])[7]);
        var keyValue = new EtcdKeyValue
        {
            Key = "p/prod/_r/tcfg/ta/p1/"u8.ToArray(),
            Value = envelope,
            ModRevision = 9,
        };
        var prefix = "p/prod/_r/"u8.ToArray();

        var record = EtcdRecordRequests.ReadListed(Keyspace, prefix, keyValue);

        Assert.Equal(key, record.Key);
        Assert.Equal(1, record.Key.PartitionDepth);
    }

    [Theory]
    [InlineData("p/prod/_r/tcfg/p0/", EtcdKeys.DepthMessage)]
    [InlineData("p/prod/_r/tcfg/p2/", EtcdRecordEnvelope.UnreadableMessage)]
    public void ReadListed_ADepthTheKeyCannotHave_IsUnavailableAndKnown(string name, string reason)
    {
        var key = Keyspace.CreateKey("cfg");
        var envelope = EtcdRecordEnvelope.Write(key, (byte[])[1]);
        var keyValue = new EtcdKeyValue
        {
            Key = Encoding.UTF8.GetBytes(name),
            Value = envelope,
            ModRevision = 9,
        };
        var prefix = "p/prod/_r/"u8.ToArray();

        var exception = Assert.Throws<CoordinationException>(() =>
            EtcdRecordRequests.ReadListed(Keyspace, prefix, keyValue)
        );

        Assert.Equal(CoordinationErrorCodes.Unavailable, exception.Code);
        Assert.False(exception.OutcomeUnknown);
        Assert.Contains(reason, exception.Message);
    }

    #endregion
}
