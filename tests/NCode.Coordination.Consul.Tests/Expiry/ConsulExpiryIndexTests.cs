// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulExpiryIndexTests
{
    private const string Prefix = "p/";
    private const ulong Deadline = 1_767_225_600_001UL;
    private const long Bucket = 1_767_225_610;

    private static readonly ConsulKeys Keys = new(Prefix);

    private static string KeyPathOf(Keyspace keyspace, string name)
    {
        var key = keyspace.CreateKey(name);

        return Keys.ForKey(key, ConsulKeys.Records);
    }

    #region AddEntries Tests

    [Fact]
    public void AddEntries_FirstCall_AppendsEntryAndRegistration()
    {
        var keyspace = new Keyspace("c", "k");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var keyPath = KeyPathOf(keyspace, "a");
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        index.AddEntries(operations, keyspacePath, keyPath, Deadline);

        var entryPath = ConsulKeys.ForExpiryEntry(keyspacePath, Bucket, keyPath);
        var registrationPath = Keys.ForRegistration(keyspacePath);
        var keyBytes = Encoding.UTF8.GetBytes(keyPath);
        var keyspaceBytes = Encoding.UTF8.GetBytes(keyspacePath);
        Assert.Equal(2, operations.Count);
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[0].Verb);
        Assert.Equal(entryPath, operations[0].Key);
        Assert.Equal(keyBytes, operations[0].Value);
        Assert.Equal(ConsulTxnKv.Verbs.Set, operations[1].Verb);
        Assert.Equal(registrationPath, operations[1].Key);
        Assert.Equal(keyspaceBytes, operations[1].Value);
    }

    [Fact]
    public void AddEntries_AfterMarkRegistered_AppendsEntryOnly()
    {
        var keyspace = new Keyspace("c", "k");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var keyPath = KeyPathOf(keyspace, "a");
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        index.AddEntries(operations, keyspacePath, keyPath, Deadline);
        index.MarkRegistered(keyspacePath);
        operations.Clear();

        index.AddEntries(operations, keyspacePath, keyPath, Deadline);

        var entry = Assert.Single(operations);
        var entryPath = ConsulKeys.ForExpiryEntry(keyspacePath, Bucket, keyPath);
        Assert.Equal(entryPath, entry.Key);
    }

    [Fact]
    public void AddEntries_WithoutMarkRegistered_AppendsRegistrationAgain()
    {
        var keyspace = new Keyspace("c", "k");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var keyPath = KeyPathOf(keyspace, "a");
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        index.AddEntries(operations, keyspacePath, keyPath, Deadline);
        operations.Clear();

        index.AddEntries(operations, keyspacePath, keyPath, Deadline);

        Assert.Equal(2, operations.Count);
    }

    [Fact]
    public void AddEntries_OtherKeyspace_AppendsEntryAndRegistration()
    {
        var keyspace = new Keyspace("c", "k");
        var other = new Keyspace("c", "other");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var otherPath = Keys.ForKeyspace(other);
        var otherKeyPath = KeyPathOf(other, "a");
        var index = new ConsulExpiryIndex(Keys);
        index.MarkRegistered(keyspacePath);
        var operations = new List<ConsulTxnKv>();

        index.AddEntries(operations, otherPath, otherKeyPath, Deadline);

        var registrationPath = Keys.ForRegistration(otherPath);
        Assert.Equal(2, operations.Count);
        Assert.Equal(registrationPath, operations[1].Key);
    }

    [Fact]
    public void AddEntries_KeyspacePathOutsidePrefix_Throws()
    {
        var keyspace = new Keyspace("c", "k");
        var keyPath = KeyPathOf(keyspace, "a");
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        var exception = Assert.Throws<ArgumentException>(() =>
            index.AddEntries(operations, "q/c/tk/", keyPath, Deadline)
        );

        Assert.Equal("keyspacePath", exception.ParamName);
        Assert.Empty(operations);
    }

    [Fact]
    public void AddEntries_KeyPathOutsideKeyspace_Throws()
    {
        var keyspace = new Keyspace("c", "k");
        var other = new Keyspace("c", "other");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var otherKeyPath = KeyPathOf(other, "a");
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        var exception = Assert.Throws<ArgumentException>(() =>
            index.AddEntries(operations, keyspacePath, otherKeyPath, Deadline)
        );

        Assert.Equal("keyPath", exception.ParamName);
        Assert.Empty(operations);
    }

    [Fact]
    public void AddEntries_NullOperations_Throws()
    {
        var keyspace = new Keyspace("c", "k");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var keyPath = KeyPathOf(keyspace, "a");
        var index = new ConsulExpiryIndex(Keys);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            index.AddEntries(null!, keyspacePath, keyPath, Deadline)
        );

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public void AddEntries_NullKeyspacePath_Throws()
    {
        var keyspace = new Keyspace("c", "k");
        var keyPath = KeyPathOf(keyspace, "a");
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            index.AddEntries(operations, null!, keyPath, Deadline)
        );

        Assert.Equal("keyspacePath", exception.ParamName);
    }

    [Fact]
    public void AddEntries_NullKeyPath_Throws()
    {
        var keyspace = new Keyspace("c", "k");
        var keyspacePath = Keys.ForKeyspace(keyspace);
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            index.AddEntries(operations, keyspacePath, null!, Deadline)
        );

        Assert.Equal("keyPath", exception.ParamName);
    }

    #endregion

    #region MarkRegistered Tests

    [Fact]
    public void MarkRegistered_NullKeyspacePath_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);

        var exception = Assert.Throws<ArgumentNullException>(() => index.MarkRegistered(null!));

        Assert.Equal("keyspacePath", exception.ParamName);
    }

    #endregion
}
