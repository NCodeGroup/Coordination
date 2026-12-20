// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Server.Tests;

public sealed class EtcdRequestSizeTests
{
    #region Of Tests

    [Fact]
    public void Of_RangeRequest_AddsKeyAndRangeEnd()
    {
        var request = new EtcdRangeRequest { Key = new byte[3], RangeEnd = new byte[4] };

        var result = EtcdRequestSize.Of(request);

        Assert.Equal(7, result);
    }

    [Fact]
    public void Of_PutRequest_AddsKeyAndValue()
    {
        var request = new EtcdPutRequest { Key = new byte[3], Value = new byte[10] };

        var result = EtcdRequestSize.Of(request);

        Assert.Equal(13, result);
    }

    [Fact]
    public void Of_DeleteRangeRequest_AddsKeyAndRangeEnd()
    {
        var request = new EtcdDeleteRangeRequest { Key = new byte[2] };

        var result = EtcdRequestSize.Of(request);

        Assert.Equal(2, result);
    }

    [Fact]
    public void Of_EmptyTxn_ReturnsZero()
    {
        var request = new EtcdTxnRequest();

        var result = EtcdRequestSize.Of(request);

        Assert.Equal(0, result);
    }

    [Fact]
    public void Of_TxnWithEveryOperationAndANestedTxn_AddsEachOne()
    {
        var request = new EtcdTxnRequest
        {
            Compare = [new EtcdCompare { Key = new byte[8], Value = new byte[16] }],
            Success =
            [
                new EtcdRequestOp
                {
                    RequestDeleteRange = new EtcdDeleteRangeRequest { Key = new byte[32] },
                },
                new EtcdRequestOp
                {
                    RequestTxn = new EtcdTxnRequest
                    {
                        Compare = [new EtcdCompare { Key = new byte[1], RangeEnd = new byte[2] }],
                        Success =
                        [
                            new EtcdRequestOp
                            {
                                RequestPut = new EtcdPutRequest { Key = new byte[4] },
                            },
                        ],
                    },
                },
            ],
            Failure =
            [
                new EtcdRequestOp { RequestRange = new EtcdRangeRequest { Key = new byte[64] } },
            ],
        };

        var result = EtcdRequestSize.Of(request);

        Assert.Equal(127, result);
    }

    [Fact]
    public void Of_NullTxnRequest_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRequestSize.Of((EtcdTxnRequest)null!)
        );

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public void Of_NullRangeRequest_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRequestSize.Of((EtcdRangeRequest)null!)
        );

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public void Of_NullPutRequest_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRequestSize.Of((EtcdPutRequest)null!)
        );

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public void Of_NullDeleteRangeRequest_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRequestSize.Of((EtcdDeleteRangeRequest)null!)
        );

        Assert.Equal("request", exception.ParamName);
    }

    [Fact]
    public void Of_NullCompare_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRequestSize.Of((EtcdCompare)null!)
        );

        Assert.Equal("compare", exception.ParamName);
    }

    [Fact]
    public void Of_NullOperation_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() =>
            EtcdRequestSize.Of((EtcdRequestOp)null!)
        );

        Assert.Equal("operation", exception.ParamName);
    }

    #endregion
}
