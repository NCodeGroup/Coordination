// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Tallies;

/// <summary>
/// One call that adds to one or more tallies in one atomic step, and the outcome that its caller waits for.
/// </summary>
/// <param name="steps">The additions, applied in order.</param>
/// <param name="cancellationToken">The caller's token, which drops the call while it waits for a group.</param>
/// <exception cref="ArgumentNullException">The steps are null.</exception>
// ADR-1060 rules 1, 3 and 4.
internal sealed class EtcdTallyCall(EtcdTallyStep[] steps, CancellationToken cancellationToken)
{
    /// <summary>
    /// Gets the source of the outcome, whose waiters never run on the thread that settles the call.
    /// </summary>
    private TaskCompletionSource<CounterBatchResult> Source { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets the additions, applied in order.
    /// </summary>
    public EtcdTallyStep[] Steps { get; } = steps ?? throw new ArgumentNullException(nameof(steps));

    /// <summary>
    /// Gets the tally of each step, in the order of the steps.
    /// </summary>
    public List<EtcdTally> StepTallies { get; } = new(steps.Length);

    /// <summary>
    /// Gets the tallies that the call adds to, each once.
    /// </summary>
    public List<EtcdTally> Tallies { get; } = new(steps.Length);

    /// <summary>
    /// Gets the execution context of the caller, or null when the caller suppressed its flow.
    /// </summary>
    public ExecutionContext? Context { get; } = ExecutionContext.Capture();

    /// <summary>
    /// Gets a value indicating whether the caller canceled the call.
    /// </summary>
    public bool IsCanceled => cancellationToken.IsCancellationRequested;

    /// <summary>
    /// Gets the outcome: the count after each step that applied, or the failure.
    /// </summary>
    public Task<CounterBatchResult> Outcome => Source.Task;

    /// <summary>
    /// Settles the call with its result.
    /// </summary>
    /// <param name="result">The count after each step that applied.</param>
    public void Complete(CounterBatchResult result) => Source.TrySetResult(result);

    /// <summary>
    /// Settles the call with a failure.
    /// </summary>
    /// <param name="exception">The failure.</param>
    public void Fail(Exception exception)
    {
        Source.TrySetException(exception);

        // A caller that canceled no longer reads the outcome, and a read marks the failure as observed.
        _ = Source.Task.Exception;
    }
}
