// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace NCode.Coordination.Etcd.Wire.Tests;

public sealed class EtcdJsonContextTests
{
    #region Read Tests

    [Fact]
    public void Read_RangeBodyWithSpaces_ReadsEveryValue()
    {
        const string json =
            "{\"header\":{\"cluster_id\":\"1\", \"member_id\":\"10276657743932975437\", \"revision\":\"9\", \"raft_term\":\"2\"}, "
            + "\"kvs\":[{\"key\":\"YS8=\", \"create_revision\":\"3\", \"mod_revision\":\"4\", \"version\":\"2\", "
            + "\"value\":\"AQI=\", \"lease\":\"5\"}], \"count\":\"1\"}";

        var response = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdRangeResponse);

        Assert.NotNull(response);
        Assert.NotNull(response.Header);
        Assert.Equal(10276657743932975437UL, response.Header.MemberId);
        Assert.Equal(9L, response.Header.Revision);
        Assert.Equal(1L, response.Count);
        Assert.False(response.More);
        var kv = Assert.Single(response.Kvs);
        var expectedKey = "a/"u8.ToArray();
        byte[] expectedValue = [1, 2];
        Assert.Equal(expectedKey, kv.Key);
        Assert.Equal(expectedValue, kv.Value);
        Assert.Equal(3L, kv.CreateRevision);
        Assert.Equal(4L, kv.ModRevision);
        Assert.Equal(2L, kv.Version);
        Assert.Equal(5L, kv.Lease);
    }

    [Fact]
    public void Read_ErrorBody_ReadsCodeAndMessage()
    {
        const string json =
            "{\"error\":\"etcdserver: user name is empty\",\"code\":5,\"message\":\"not found\"}";

        var response = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdErrorResponse);

        Assert.NotNull(response);
        Assert.Equal(5, response.Code);
        Assert.Equal("not found", response.Message);
    }

    [Fact]
    public void Read_TxnBodyWithoutSucceeded_ReadsFalseAndRangeResponse()
    {
        const string json =
            "{\"header\":{\"revision\":\"7\"},\"responses\":[{\"response_range\":{\"header\":{\"revision\":\"7\"}}}]}";

        var response = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdTxnResponse);

        Assert.NotNull(response);
        Assert.False(response.Succeeded);
        var operation = Assert.Single(response.Responses);
        Assert.NotNull(operation.ResponseRange);
        Assert.NotNull(operation.ResponseRange.Header);
        Assert.Equal(7L, operation.ResponseRange.Header.Revision);
    }

    [Fact]
    public void Read_KeepAliveResultWithoutTtl_ReadsTtlZero()
    {
        const string json = "{\"result\":{\"ID\":\"7587899687394093318\"}}\n";

        var response = JsonSerializer.Deserialize(
            json,
            EtcdJsonContext.Default.EtcdLeaseKeepAliveResponse
        );

        Assert.NotNull(response);
        Assert.NotNull(response.Result);
        Assert.Equal(7587899687394093318L, response.Result.Id);
        Assert.Equal(0L, response.Result.Ttl);
    }

    [Fact]
    public void Read_LeaseBodyWithNegativeTtl_ReadsTtl()
    {
        const string json = "{\"ID\":\"1\",\"TTL\":\"-1\",\"grantedTTL\":\"2\"}";

        var response = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdLeaseResponse);

        Assert.NotNull(response);
        Assert.Equal(1L, response.Id);
        Assert.Equal(-1L, response.Ttl);
    }

    [Fact]
    public void Read_StatusBodyWithUnknownFields_ReadsVersionAndLeader()
    {
        const string json =
            "{\"header\":{\"member_id\":\"1\"},\"version\":\"3.7.4\",\"dbSize\":\"20480\",\"leader\":\"10276657743932975437\","
            + "\"raftIndex\":\"5\",\"storageVersion\":\"3.7.0\"}";

        var response = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdStatusResponse);

        Assert.NotNull(response);
        Assert.Equal("3.7.4", response.Version);
        Assert.Equal(10276657743932975437UL, response.Leader);
        Assert.Empty(response.Errors);
        Assert.False(response.IsLearner);
    }

    [Fact]
    public void Read_MemberListWithLearner_ReadsLearner()
    {
        const string json =
            "{\"header\":{\"member_id\":\"1\"},\"members\":[{\"ID\":\"1\",\"name\":\"a\"},"
            + "{\"ID\":\"2\",\"name\":\"b\",\"isLearner\":true}]}";

        var response = JsonSerializer.Deserialize(
            json,
            EtcdJsonContext.Default.EtcdMemberListResponse
        );

        Assert.NotNull(response);
        Assert.Collection(
            response.Members,
            first =>
            {
                Assert.Equal(1UL, first.Id);
                Assert.Equal("a", first.Name);
                Assert.False(first.IsLearner);
            },
            second =>
            {
                Assert.Equal(2UL, second.Id);
                Assert.True(second.IsLearner);
            }
        );
    }

    [Fact]
    public void Read_RangeBodyWithoutKvs_ReadsNoKeys()
    {
        const string json = "{\"header\":{\"revision\":\"9\"},\"count\":\"0\"}";

        var response = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdRangeResponse);

        Assert.NotNull(response);
        Assert.Empty(response.Kvs);
    }

    [Fact]
    public void Read_RangeBodyWithNullKvs_Throws()
    {
        const string json = "{\"kvs\":null}";

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdRangeResponse)
        );
    }

    [Fact]
    public void Read_WatchCreatedLine_ReadsTheCreation()
    {
        const string json =
            "{\"result\":{\"header\":{\"cluster_id\":\"1\",\"member_id\":\"2\",\"revision\":\"4\",\"raft_term\":\"2\"},\"created\":true}}";

        var message = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdWatchMessage);

        Assert.NotNull(message);
        Assert.Null(message.Error);
        var result = Assert.IsType<EtcdWatchResponse>(message.Result);
        Assert.True(result.Created);
        Assert.False(result.Canceled);
        Assert.Equal(0L, result.CompactRevision);
        Assert.Empty(result.Events);
        Assert.Equal(4L, result.Header?.Revision);
    }

    [Fact]
    public void Read_WatchEventsLine_ReadsAPutAndADeleteWithItsPreviousValue()
    {
        const string json =
            "{\"result\":{\"header\":{\"revision\":\"4\"},\"events\":[{\"kv\":{\"key\":\"Zm9v\",\"create_revision\":\"2\",\"mod_revision\":\"3\",\"version\":\"2\",\"value\":\"YmF6\"}},"
            + "{\"type\":\"DELETE\",\"kv\":{\"key\":\"Zm9v\",\"mod_revision\":\"4\"},\"prev_kv\":{\"key\":\"Zm9v\",\"create_revision\":\"2\",\"mod_revision\":\"3\",\"version\":\"2\",\"value\":\"YmF6\"}}]}}";

        var message = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdWatchMessage);

        Assert.NotNull(message);
        var result = Assert.IsType<EtcdWatchResponse>(message.Result);
        Assert.Collection(
            result.Events,
            put =>
            {
                Assert.False(put.IsDelete);
                Assert.Null(put.PrevKv);
                Assert.Equal(3L, put.Kv?.ModRevision);
                Assert.Equal(2L, put.Kv?.Version);
            },
            delete =>
            {
                Assert.True(delete.IsDelete);
                Assert.Equal(4L, delete.Kv?.ModRevision);
                Assert.Equal(3L, delete.PrevKv?.ModRevision);
            }
        );
    }

    [Fact]
    public void Read_WatchCanceledLine_ReadsTheCompactedRevision()
    {
        const string json =
            "{\"result\":{\"header\":{\"raft_term\":\"2\"},\"canceled\":true,\"compact_revision\":\"3\"}}";

        var message = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdWatchMessage);

        Assert.NotNull(message);
        var result = Assert.IsType<EtcdWatchResponse>(message.Result);
        Assert.True(result.Canceled);
        Assert.Equal(3L, result.CompactRevision);
    }

    [Fact]
    public void Read_WatchCanceledLineWithAReason_ReadsTheReason()
    {
        const string json =
            "{\"result\":{\"header\":{\"revision\":\"4\"},\"watch_id\":\"-1\",\"created\":true,\"canceled\":true,\"cancel_reason\":\"invalid auth token\"}}";

        var message = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdWatchMessage);

        Assert.NotNull(message);
        var result = Assert.IsType<EtcdWatchResponse>(message.Result);
        Assert.True(result.Created);
        Assert.True(result.Canceled);
        Assert.Equal(0L, result.CompactRevision);
        Assert.Equal("invalid auth token", result.CancelReason);
    }

    [Fact]
    public void Read_WatchErrorLine_ReadsTheErrorAndNoResult()
    {
        const string json = "{\"error\":{\"code\":14,\"message\":\"unavailable\"}}";

        var message = JsonSerializer.Deserialize(json, EtcdJsonContext.Default.EtcdWatchMessage);

        Assert.NotNull(message);
        Assert.Null(message.Result);
        Assert.NotNull(message.Error);
    }

    #endregion

    #region Write Tests

    [Fact]
    public void Write_PutRequest_WritesBase64AndStringNumbers()
    {
        var request = new EtcdPutRequest
        {
            Key = "a/"u8.ToArray(),
            Value = [1, 2],
            Lease = 5,
        };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdPutRequest);

        Assert.Equal("{\"key\":\"YS8=\",\"value\":\"AQI=\",\"lease\":\"5\"}", json);
    }

    [Fact]
    public void Write_PutRequestThatKeepsTheLease_WritesIgnoreLease()
    {
        var request = new EtcdPutRequest
        {
            Key = "a/"u8.ToArray(),
            Value = [1, 2],
            IgnoreLease = true,
        };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdPutRequest);

        Assert.Equal("{\"key\":\"YS8=\",\"value\":\"AQI=\",\"ignore_lease\":true}", json);
    }

    [Fact]
    public void Write_TxnRequest_OmitsDefaults()
    {
        var key = "b/"u8.ToArray();
        var request = new EtcdTxnRequest
        {
            Compare =
            [
                new EtcdCompare
                {
                    Result = EtcdCompare.Results.Equal,
                    Target = EtcdCompare.Targets.Create,
                    Key = key,
                },
            ],
            Success = [new EtcdRequestOp { RequestPut = new EtcdPutRequest { Key = key } }],
            Failure = [new EtcdRequestOp { RequestRange = new EtcdRangeRequest { Key = key } }],
        };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdTxnRequest);

        Assert.Equal(
            "{\"compare\":[{\"result\":\"EQUAL\",\"target\":\"CREATE\",\"key\":\"Yi8=\"}],"
                + "\"success\":[{\"request_put\":{\"key\":\"Yi8=\"}}],\"failure\":[{\"request_range\":{\"key\":\"Yi8=\"}}]}",
            json
        );
    }

    [Fact]
    public void Write_LeaseRequest_WritesTtlAsString()
    {
        var request = new EtcdLeaseRequest { Ttl = 2 };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdLeaseRequest);

        Assert.Equal("{\"TTL\":\"2\"}", json);
    }

    [Fact]
    public void Write_StatusRequest_WritesEmptyObject()
    {
        var request = new EtcdStatusRequest();

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdStatusRequest);

        Assert.Equal("{}", json);
    }

    [Fact]
    public void Write_TxnRequestWithOnlySuccess_WritesEmptyCompareAndFailure()
    {
        var range = new EtcdRangeRequest { Key = "b/"u8.ToArray() };
        var request = new EtcdTxnRequest { Success = [new EtcdRequestOp { RequestRange = range }] };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdTxnRequest);

        Assert.Equal(
            "{\"compare\":[],\"success\":[{\"request_range\":{\"key\":\"Yi8=\"}}],\"failure\":[]}",
            json
        );
    }

    [Fact]
    public void Write_WatchRequest_WritesTheCreationWithStringRevisions()
    {
        var create = new EtcdWatchCreateRequest
        {
            Key = "a/"u8.ToArray(),
            RangeEnd = "a0"u8.ToArray(),
            StartRevision = 7,
            ProgressNotify = true,
            PrevKv = true,
        };
        var request = new EtcdWatchRequest { CreateRequest = create };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdWatchRequest);

        Assert.Equal(
            "{\"create_request\":{\"key\":\"YS8=\",\"range_end\":\"YTA=\",\"start_revision\":\"7\",\"progress_notify\":true,\"prev_kv\":true}}",
            json
        );
    }

    [Fact]
    public void Write_WatchRequestOfOneKey_OmitsTheRangeEnd()
    {
        var create = new EtcdWatchCreateRequest { Key = "a/"u8.ToArray(), StartRevision = 1 };
        var request = new EtcdWatchRequest { CreateRequest = create };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdWatchRequest);

        Assert.Equal("{\"create_request\":{\"key\":\"YS8=\",\"start_revision\":\"1\"}}", json);
    }

    [Fact]
    public void Write_RangeRequestWithALeastModification_WritesItAsString()
    {
        var request = new EtcdRangeRequest
        {
            Key = "a/"u8.ToArray(),
            CountOnly = true,
            MinModRevision = 9,
        };

        var json = JsonSerializer.Serialize(request, EtcdJsonContext.Default.EtcdRangeRequest);

        Assert.Equal("{\"key\":\"YS8=\",\"count_only\":true,\"min_mod_revision\":\"9\"}", json);
    }

    #endregion
}
