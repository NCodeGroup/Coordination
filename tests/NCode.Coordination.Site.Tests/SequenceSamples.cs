// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's sequence guide and example, so it mirrors no single type.
public sealed class SequenceSamples
{
    #region NextAsync Tests

    [Fact]
    public async Task NextAsync_WhenCalledTwice_ReturnsAHigherNumber()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sequences = services.GetRequiredService<ISequenceService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SequenceGuide
        var keyspace = new Keyspace("shop");
        var key = keyspace.CreateKey("order-number");
        var first = await sequences.NextAsync(key, null, cancellationToken);
        var second = await sequences.NextAsync(key, null, cancellationToken);
        Console.WriteLine($"Orders {first} and {second}.");
        // end-snippet

        Assert.True(second > first);
    }

    #endregion

    #region ReserveAsync Tests

    [Fact]
    public async Task ReserveAsync_WhenTwoNodesReserve_GivesThemBlocksThatDoNotOverlap()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sequences = services.GetRequiredService<ISequenceService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: SequenceExample
        // Each import node takes 1,000 numbers in one call, then hands them out from memory.
        const int blockSize = 1_000;
        var keyspace = new Keyspace("shop");
        var key = keyspace.CreateKey("ticket-number");
        var nodeA = await sequences.ReserveAsync(key, blockSize, null, cancellationToken);
        var nodeB = await sequences.ReserveAsync(key, blockSize, null, cancellationToken);
        Console.WriteLine($"Node A hands out {nodeA.First} to {nodeA.Last}.");
        Console.WriteLine($"Node B hands out {nodeB.First} to {nodeB.Last}.");
        // end-snippet

        Assert.Equal(blockSize, nodeA.Count);
        Assert.Equal(blockSize, nodeB.Count);
        Assert.True(nodeB.First > nodeA.Last);
    }

    #endregion
}
