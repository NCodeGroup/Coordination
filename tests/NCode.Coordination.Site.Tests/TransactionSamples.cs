// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's transaction guide and example, so it mirrors no single type.
public sealed class TransactionSamples
{
    #region ExecuteAsync Tests

    [Fact]
    public async Task ExecuteAsync_WhenTheOrderIsNew_WritesTheOrderAndItsIndexEntry()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var records = services.GetRequiredService<IRecordService>();
        var transactions = services.GetRequiredService<ITransactionService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: TransactionGuide
        var keyspace = new Keyspace("shop");
        var order = keyspace.CreateKey("order", 42);
        var index = keyspace.CreateKey("orders-by-customer", "alice", 42);
        var body = "2 lamps"u8.ToArray();
        var persistent = RecordLifetime.Persistent;

        // Write the order and its index entry together, and only when the order is new.
        var isNew = RecordCondition.Absent(order);
        var putOrder = RecordWrite.Put(order, body, persistent);
        var putIndex = RecordWrite.Put(index, body, persistent);
        var transaction = new RecordTransaction([isNew], [putOrder, putIndex]);
        var result = await transactions.ExecuteAsync(transaction, null, cancellationToken);
        // end-snippet

        Assert.True(result.Succeeded);
        var storedOrder = await records.ReadAsync(order, null, cancellationToken);
        var storedIndex = await records.ReadAsync(index, null, cancellationToken);
        Assert.NotNull(storedOrder);
        Assert.NotNull(storedIndex);
    }

    [Fact]
    public async Task ExecuteAsync_WhenTheNewNameIsTaken_KeepsBothNamesAsTheyWere()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var records = services.GetRequiredService<IRecordService>();
        var transactions = services.GetRequiredService<ITransactionService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: TransactionExample
        var keyspace = new Keyspace("shop");
        var oldName = keyspace.CreateKey("shop-name", "lamps");
        var newName = keyspace.CreateKey("shop-name", "lights");
        var alice = "alice"u8.ToArray();
        var bob = "bob"u8.ToArray();
        var persistent = RecordLifetime.Persistent;
        await records.CreateAsync(oldName, alice, persistent, null, cancellationToken);
        await records.CreateAsync(newName, bob, persistent, null, cancellationToken);

        // Rename only when Alice still owns the old name and nobody has the new one.
        var stillOwned = RecordCondition.ValueEquals(oldName, alice);
        var isFree = RecordCondition.Absent(newName);
        var deleteOld = RecordWrite.Delete(oldName);
        var putNew = RecordWrite.Put(newName, alice, persistent);
        var rename = new RecordTransaction([stillOwned, isFree], [deleteOld, putNew]);
        var result = await transactions.ExecuteAsync(rename, null, cancellationToken);
        if (result.Status == TransactionStatus.Failed)
            Console.WriteLine("The name lights is taken: Alice keeps lamps.");
        // end-snippet

        Assert.Equal(TransactionStatus.Failed, result.Status);
        var kept = await records.ReadAsync(oldName, null, cancellationToken);
        var taken = await records.ReadAsync(newName, null, cancellationToken);
        Assert.NotNull(kept);
        Assert.NotNull(taken);
        var keptOwner = kept.Value.ToArray();
        var takenOwner = taken.Value.ToArray();
        Assert.Equal(alice, keptOwner);
        Assert.Equal(bob, takenOwner);
    }

    #endregion
}
