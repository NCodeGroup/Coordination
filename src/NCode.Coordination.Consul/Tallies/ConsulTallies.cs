// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// The calls of one provider instance that add to counters, sequences or topics of one kind: the calls that arrive
/// while a transaction is in flight share the next one.
/// </summary>
/// <typeparam name="TInput">The type of a call's input.</typeparam>
/// <typeparam name="TResult">The type of a call's result.</typeparam>
/// <param name="runner">The runner that writes a group.</param>
/// <param name="maxTargets">The most distinct keys that a group writes, which a single call may pass.</param>
/// <param name="maxCallsPerTarget">The most calls of a group that write one key.</param>
/// <exception cref="ArgumentNullException">The runner is null.</exception>
// ADR-1064 rule 1.
internal sealed class ConsulTallies<TInput, TResult>(
    ConsulTallyRunner<TInput, TResult> runner,
    int maxTargets,
    int maxCallsPerTarget
)
{
    private ConsulTallyRunner<TInput, TResult> Runner { get; } =
        runner ?? throw new ArgumentNullException(nameof(runner));

    private int MaxTargets { get; } = maxTargets;

    private int MaxCallsPerTarget { get; } = maxCallsPerTarget;

    private Lock Gate { get; } = new();

    private Queue<ConsulTallyCall<TInput, TResult>> Pending { get; } = new();

    private bool IsRunning { get; set; }

    /// <summary>
    /// Adds a call to the next group and waits for its result.
    /// </summary>
    /// <param name="input">The input of the call.</param>
    /// <param name="targets">The distinct keys that the call writes.</param>
    /// <param name="cancellationToken">The token that cancels the wait.</param>
    /// <returns>The result of the call.</returns>
    /// <exception cref="ArgumentNullException">The targets are null.</exception>
    public async ValueTask<TResult> AddAsync(
        TInput input,
        ConsulTallyTarget[] targets,
        CancellationToken cancellationToken
    )
    {
        var call = new ConsulTallyCall<TInput, TResult>(input, targets, cancellationToken);

        bool start;

        // A block, not a using declaration: the drain starts once the gate is released.
        using (Gate.EnterScope())
        {
            Pending.Enqueue(call);
            start = !IsRunning;
            IsRunning = true;
        }

        if (start)
        {
            // The task is discarded on purpose: DrainAsync fails the calls of a group whose runner throws.
            _ = Task.Run(() => DrainAsync(), CancellationToken.None);
        }

        return await call.Outcome.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            var group = TakeGroup();
            if (group.Count == 0)
            {
                return;
            }

            try
            {
                await Runner.RunAsync(group, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                foreach (var call in group)
                {
                    call.Fail(exception);
                }
            }
        }
    }

    // Takes the calls at the front of the line that fit one group, and stops at the first that doesn't, so no call
    // passes an earlier one.
    private List<ConsulTallyCall<TInput, TResult>> TakeGroup()
    {
        var group = new List<ConsulTallyCall<TInput, TResult>>(MaxTargets);
        List<ConsulTallyCall<TInput, TResult>>? canceled = null;
        var counts = new Dictionary<string, int>(MaxTargets, StringComparer.Ordinal);

        // A block, not a using declaration: the canceled calls fail once the gate is released.
        using (Gate.EnterScope())
        {
            while (Pending.Count > 0)
            {
                var call = Pending.Peek();
                if (call.IsCanceled)
                {
                    Pending.Dequeue();
                    canceled ??= [];
                    canceled.Add(call);
                    continue;
                }

                if (group.Count > 0 && !Fits(group, call, counts))
                {
                    break;
                }

                Pending.Dequeue();
                group.Add(call);
                foreach (var target in call.Targets)
                {
                    counts[target.Path] = counts.GetValueOrDefault(target.Path) + 1;
                }
            }

            if (group.Count == 0)
            {
                IsRunning = false;
            }
        }

        if (canceled is not null)
        {
            foreach (var call in canceled)
            {
                var cancellation = new OperationCanceledException(call.CancellationToken);
                call.Fail(cancellation);
            }
        }

        return group;
    }

    private bool Fits(
        List<ConsulTallyCall<TInput, TResult>> group,
        ConsulTallyCall<TInput, TResult> call,
        Dictionary<string, int> counts
    )
    {
        var distinct = counts.Count;
        if (!SameKeyspace(group[0], call))
        {
            return false;
        }

        foreach (var target in call.Targets)
        {
            if (!counts.TryGetValue(target.Path, out var calls))
            {
                distinct++;
            }
            else if (calls >= MaxCallsPerTarget)
            {
                return false;
            }
        }

        return distinct <= MaxTargets;
    }

    // A group registers its keyspace once, so its calls write one keyspace.
    private static bool SameKeyspace(
        ConsulTallyCall<TInput, TResult> first,
        ConsulTallyCall<TInput, TResult> call
    ) => first.Targets[0].Key.Keyspace == call.Targets[0].Key.Keyspace;
}
