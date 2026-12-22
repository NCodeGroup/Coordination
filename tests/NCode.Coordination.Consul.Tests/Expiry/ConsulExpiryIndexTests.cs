// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Expiry.Tests;

public sealed class ConsulExpiryIndexTests
{
    private const string Prefix = "p/";
    private const string KeyName = "a";
    private const string OutsidePrefix = "q/c/tk/";
    private const ulong Deadline = 1_767_225_600_001UL;
    private const long Bucket = 1_767_225_610;

    private static ConsulKeys Keys { get; } = new(Prefix);

    private static Keyspace Keyspace { get; } = new("c", "k");

    private static Keyspace Other { get; } = new("c", "other");

    private static string KeyspacePath { get; } = Keys.ForKeyspace(Keyspace);

    private static string KeyPathOf(Keyspace keyspace)
    {
        var key = keyspace.CreateKey(KeyName);

        return Keys.ForKey(key, ConsulKeys.Records);
    }

    private static ConsulExpiringKey ExpiringKey()
    {
        var keyPath = KeyPathOf(Keyspace);

        return new ConsulExpiringKey(KeyspacePath, keyPath, Deadline);
    }

    #region AddEntries Tests

    [Fact]
    public void AddEntries_FirstCall_AppendsEntryAndRegistration()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var key = ExpiringKey();

        index.AddEntries(operations, key);

        var entryPath = ConsulKeys.ForExpiryEntry(KeyspacePath, Bucket, key.KeyPath);
        var registrationPath = Keys.ForRegistration(KeyspacePath);
        var keyBytes = Encoding.UTF8.GetBytes(key.KeyPath);
        var keyspaceBytes = Encoding.UTF8.GetBytes(KeyspacePath);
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
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var key = ExpiringKey();
        index.MarkRegistered(KeyspacePath);

        index.AddEntries(operations, key);

        var entry = Assert.Single(operations);
        var entryPath = ConsulKeys.ForExpiryEntry(KeyspacePath, Bucket, key.KeyPath);
        Assert.Equal(entryPath, entry.Key);
    }

    [Fact]
    public void AddEntries_WithoutMarkRegistered_AppendsRegistrationAgain()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var key = ExpiringKey();
        index.AddEntries(operations, key);
        operations.Clear();

        index.AddEntries(operations, key);

        Assert.Equal(2, operations.Count);
    }

    [Fact]
    public void AddEntries_OtherKeyspace_AppendsItsRegistration()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var otherPath = Keys.ForKeyspace(Other);
        var otherKeyPath = KeyPathOf(Other);
        var key = new ConsulExpiringKey(otherPath, otherKeyPath, Deadline);
        index.MarkRegistered(KeyspacePath);

        index.AddEntries(operations, key);

        var registrationPath = Keys.ForRegistration(otherPath);
        Assert.Equal(2, operations.Count);
        Assert.Equal(registrationPath, operations[1].Key);
    }

    [Fact]
    public void AddEntries_NullOperations_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var key = ExpiringKey();

        var exception = Assert.Throws<ArgumentNullException>(() => index.AddEntries(null!, key));

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public void AddEntries_KeyspacePathOutsidePrefix_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var keyPath = KeyPathOf(Keyspace);
        var key = new ConsulExpiringKey(OutsidePrefix, keyPath, Deadline);

        var exception = Assert.Throws<ArgumentException>(() => index.AddEntries(operations, key));

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region AddEntry Tests

    [Fact]
    public void AddEntry_KeyOfAKeyspaceNotRegistered_AppendsItsEntryOnly()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var key = ExpiringKey();

        index.AddEntry(operations, key);

        var entry = Assert.Single(operations);
        var entryPath = ConsulKeys.ForExpiryEntry(KeyspacePath, Bucket, key.KeyPath);
        Assert.Equal(entryPath, entry.Key);
    }

    [Fact]
    public void AddEntry_NullOperations_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var key = ExpiringKey();

        var exception = Assert.Throws<ArgumentNullException>(() => index.AddEntry(null!, key));

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public void AddEntry_NullKeyspacePath_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var keyPath = KeyPathOf(Keyspace);
        var key = new ConsulExpiringKey(null!, keyPath, Deadline);

        var exception = Assert.Throws<ArgumentNullException>(() => index.AddEntry(operations, key));

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void AddEntry_NullKeyPath_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var key = new ConsulExpiringKey(KeyspacePath, null!, Deadline);

        var exception = Assert.Throws<ArgumentNullException>(() => index.AddEntry(operations, key));

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void AddEntry_KeyspacePathOutsidePrefix_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var keyPath = KeyPathOf(Keyspace);
        var key = new ConsulExpiringKey(OutsidePrefix, keyPath, Deadline);

        var exception = Assert.Throws<ArgumentException>(() => index.AddEntry(operations, key));

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void AddEntry_KeyspacePathOutsidePrefix_AppendsNothing()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var keyPath = KeyPathOf(Keyspace);
        var key = new ConsulExpiringKey(OutsidePrefix, keyPath, Deadline);

        var exception = Record.Exception(() => index.AddEntry(operations, key));

        Assert.IsType<ArgumentException>(exception);
        Assert.Empty(operations);
    }

    [Fact]
    public void AddEntry_KeyPathOutsideKeyspace_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        var otherKeyPath = KeyPathOf(Other);
        var key = new ConsulExpiringKey(KeyspacePath, otherKeyPath, Deadline);

        var exception = Assert.Throws<ArgumentException>(() => index.AddEntry(operations, key));

        Assert.Equal("key", exception.ParamName);
    }

    #endregion

    #region AddRegistration Tests

    [Fact]
    public void AddRegistration_KeyspaceNotRegistered_AppendsItsRegistration()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        index.AddRegistration(operations, KeyspacePath);

        var registration = Assert.Single(operations);
        var registrationPath = Keys.ForRegistration(KeyspacePath);
        Assert.Equal(registrationPath, registration.Key);
    }

    [Fact]
    public void AddRegistration_AfterMarkRegistered_AppendsNothing()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();
        index.MarkRegistered(KeyspacePath);

        index.AddRegistration(operations, KeyspacePath);

        Assert.Empty(operations);
    }

    [Fact]
    public void AddRegistration_NullOperations_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);

        var exception = Assert.Throws<ArgumentNullException>(() =>
            index.AddRegistration(null!, KeyspacePath)
        );

        Assert.Equal("operations", exception.ParamName);
    }

    [Fact]
    public void AddRegistration_NullKeyspacePath_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        var exception = Assert.Throws<ArgumentNullException>(() =>
            index.AddRegistration(operations, null!)
        );

        Assert.Equal("keyspacePath", exception.ParamName);
    }

    [Fact]
    public void AddRegistration_KeyspacePathOutsidePrefix_Throws()
    {
        var index = new ConsulExpiryIndex(Keys);
        var operations = new List<ConsulTxnKv>();

        var exception = Assert.Throws<ArgumentException>(() =>
            index.AddRegistration(operations, OutsidePrefix)
        );

        Assert.Equal("keyspacePath", exception.ParamName);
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
