// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace NCode.Coordination.Consul.Wire.Tests;

public sealed class ConsulJsonContextTests
{
    #region Read Tests

    [Fact]
    public void Read_KvBody_ReadsEveryValue()
    {
        const string json =
            "[{\"LockIndex\":0,\"Key\":\"ncode-coordination/x/\",\"Flags\":1734792000000,\"Value\":\"aGVsbG8=\","
            + "\"CreateIndex\":26,\"ModifyIndex\":26}]";

        var entries = JsonSerializer.Deserialize(
            json,
            ConsulJsonContext.Default.ConsulKvEntryArray
        );

        Assert.NotNull(entries);
        var entry = Assert.Single(entries);
        var expectedValue = "hello"u8.ToArray();
        Assert.Equal(0UL, entry.LockIndex);
        Assert.Equal("ncode-coordination/x/", entry.Key);
        Assert.Equal(1734792000000UL, entry.Flags);
        Assert.Equal(expectedValue, entry.Value);
        Assert.Null(entry.Session);
        Assert.Equal(26UL, entry.CreateIndex);
        Assert.Equal(26UL, entry.ModifyIndex);
    }

    [Fact]
    public void Read_TxnBodyWithNullErrors_ReadsOneResultAndNoError()
    {
        const string json =
            "{\"Results\":[{\"KV\":{\"LockIndex\":0,\"Key\":\"a/\",\"Flags\":5,\"Value\":null,\"CreateIndex\":31,"
            + "\"ModifyIndex\":31}}],\"Errors\":null}";

        var response = JsonSerializer.Deserialize(
            json,
            ConsulJsonContext.Default.ConsulTxnResponse
        );

        Assert.NotNull(response);
        var result = Assert.Single(response.Results);
        Assert.NotNull(result.Kv);
        Assert.Equal("a/", result.Kv.Key);
        Assert.Equal(5UL, result.Kv.Flags);
        Assert.Null(result.Kv.Value);
        Assert.Equal(31UL, result.Kv.ModifyIndex);
        Assert.Empty(response.Errors);
    }

    [Fact]
    public void Read_TxnBodyWithNullResults_ReadsNoResultAndTheErrorIndex()
    {
        const string json =
            "{\"Results\":null,\"Errors\":[{\"OpIndex\":1,\"What\":\"failed index check\"}],\"Index\":0}";

        var response = JsonSerializer.Deserialize(
            json,
            ConsulJsonContext.Default.ConsulTxnResponse
        );

        Assert.NotNull(response);
        Assert.Empty(response.Results);
        var error = Assert.Single(response.Errors);
        Assert.Equal(1, error.OpIndex);
        Assert.Equal("failed index check", error.What);
    }

    [Fact]
    public void Read_SessionBody_ReadsTtl()
    {
        const string json =
            "[{\"ID\":\"3cfd18ed-aff1-b23e-6c63-5844d71783d0\",\"Node\":\"c0\",\"LockDelay\":0,\"Behavior\":\"delete\","
            + "\"TTL\":\"10s\",\"ServiceChecks\":null}]";

        var sessions = JsonSerializer.Deserialize(
            json,
            ConsulJsonContext.Default.ConsulSessionArray
        );

        Assert.NotNull(sessions);
        var session = Assert.Single(sessions);
        Assert.Equal("3cfd18ed-aff1-b23e-6c63-5844d71783d0", session.Id);
        Assert.Equal("c0", session.Node);
        Assert.Equal("delete", session.Behavior);
        Assert.Equal("10s", session.Ttl);
    }

    [Fact]
    public void Read_VersionBody_ReadsHumanVersion()
    {
        const string json = "{\"HumanVersion\":\"2.1.1\",\"FIPS\":\"\"}";

        var version = JsonSerializer.Deserialize(json, ConsulJsonContext.Default.ConsulVersion);

        Assert.NotNull(version);
        Assert.Equal("2.1.1", version.HumanVersion);
    }

    #endregion

    #region Write Tests

    [Fact]
    public void Write_CheckNotExistsAndSet_WritesBase64AndOmitsDefaults()
    {
        ConsulTxnOperation[] operations =
        [
            new()
            {
                Kv = new ConsulTxnKv { Verb = ConsulTxnKv.Verbs.CheckNotExists, Key = "a/" },
            },
            new()
            {
                Kv = new ConsulTxnKv
                {
                    Verb = ConsulTxnKv.Verbs.Set,
                    Key = "a/",
                    Value = [1, 2],
                    Flags = 5,
                },
            },
        ];

        var json = JsonSerializer.Serialize(
            operations,
            ConsulJsonContext.Default.ConsulTxnOperationArray
        );

        Assert.Equal(
            "[{\"KV\":{\"Verb\":\"check-not-exists\",\"Key\":\"a/\"}},"
                + "{\"KV\":{\"Verb\":\"set\",\"Key\":\"a/\",\"Value\":\"AQI=\",\"Flags\":5}}]",
            json
        );
    }

    [Fact]
    public void Write_SetOfEmptyValue_WritesEmptyString()
    {
        ConsulTxnOperation[] operations =
        [
            new()
            {
                Kv = new ConsulTxnKv
                {
                    Verb = ConsulTxnKv.Verbs.Set,
                    Key = "b/",
                    Value = [],
                },
            },
        ];

        var json = JsonSerializer.Serialize(
            operations,
            ConsulJsonContext.Default.ConsulTxnOperationArray
        );

        Assert.Equal("[{\"KV\":{\"Verb\":\"set\",\"Key\":\"b/\",\"Value\":\"\"}}]", json);
    }

    [Fact]
    public void Write_SessionCreateRequest_WritesEmptyNodeChecks()
    {
        var request = new ConsulSessionCreateRequest
        {
            Name = "n",
            LockDelay = "0s",
            Behavior = "delete",
            Ttl = "10s",
            NodeChecks = [],
        };

        var json = JsonSerializer.Serialize(
            request,
            ConsulJsonContext.Default.ConsulSessionCreateRequest
        );

        Assert.Equal(
            "{\"Name\":\"n\",\"LockDelay\":\"0s\",\"Behavior\":\"delete\",\"TTL\":\"10s\",\"NodeChecks\":[]}",
            json
        );
    }

    #endregion
}
