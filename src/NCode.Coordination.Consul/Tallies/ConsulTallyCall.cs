// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// A call that adds to counters, sequences or topics, and waits for the transaction of its group.
/// </summary>
/// <typeparam name="TInput">The type of a call's input.</typeparam>
/// <typeparam name="TResult">The type of a call's result.</typeparam>
/// <param name="input">The input of the call.</param>
/// <param name="targets">The distinct keys that the call writes.</param>
/// <param name="cancellationToken">The token of the caller.</param>
// ADR-1064 rule 1.
internal sealed class ConsulTallyCall<TInput, TResult>(
    TInput input,
    ConsulTallyTarget[] targets,
    CancellationToken cancellationToken
)
{
    private TaskCompletionSource<TResult> Source { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets the input of the call.
    /// </summary>
    public TInput Input { get; } = input;

    /// <summary>
    /// Gets the distinct keys that the call writes.
    /// </summary>
    public ConsulTallyTarget[] Targets { get; } =
        targets ?? throw new ArgumentNullException(nameof(targets));

    /// <summary>
    /// Gets a value that says whether the caller canceled before the call joined a group.
    /// </summary>
    public bool IsCanceled => CancellationToken.IsCancellationRequested;

    /// <summary>
    /// Gets the token of the caller.
    /// </summary>
    public CancellationToken CancellationToken { get; } = cancellationToken;

    /// <summary>
    /// Gets the task that completes with the result of the call.
    /// </summary>
    public Task<TResult> Outcome => Source.Task;

    /// <summary>
    /// Completes the call with a result.
    /// </summary>
    /// <param name="result">The result.</param>
    public void Complete(TResult result) => Source.TrySetResult(result);

    /// <summary>
    /// Fails the call.
    /// </summary>
    /// <param name="exception">The failure.</param>
    public void Fail(Exception exception)
    {
        Source.TrySetException(exception);

        // A caller that canceled never reads the failure, and reading it here marks it observed.
        _ = Source.Task.Exception;
    }
}
