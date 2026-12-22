// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The outcome of a transaction on the key-value store.
/// </summary>
/// <param name="Applied">True when Consul committed the transaction, false when it rolled it back.</param>
/// <param name="Results">The entries that the operations of a committed transaction read or wrote.</param>
/// <param name="Errors">The failures of the operations of a transaction that rolled back.</param>
// ADR-1039 rule 4 and ADR-1040 rules 2 and 3.
internal sealed record ConsulTxnOutcome(
    bool Applied,
    ImmutableArray<ConsulKvEntry> Results,
    ImmutableArray<ConsulTxnError> Errors
)
{
    /// <summary>
    /// Returns the position of the first operation that failed in a transaction that rolled back.
    /// </summary>
    /// <returns>The least position that the failures name, or -1 when they name none.</returns>
    public int FirstFailedIndex()
    {
        var first = -1;
        foreach (var error in Errors)
        {
            if (first < 0 || error.OpIndex < first)
            {
                first = error.OpIndex;
            }
        }

        return first;
    }
}
