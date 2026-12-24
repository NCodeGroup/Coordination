// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Consul.Tallies;

/// <summary>
/// What a call gets once its group wrote: its result, or the failure that only it met.
/// </summary>
/// <typeparam name="TResult">The type of a call's result.</typeparam>
internal readonly struct ConsulTallyResult<TResult>
{
    /// <summary>
    /// Gets the result of the call, which a failed call has none of.
    /// </summary>
    public TResult Result { get; init; }

    /// <summary>
    /// Gets the failure of the call, or null when it has a result.
    /// </summary>
    public Exception? Error { get; init; }

    /// <summary>
    /// Gives a call its outcome.
    /// </summary>
    /// <typeparam name="TInput">The type of the call's input.</typeparam>
    /// <param name="call">The call.</param>
    public void Settle<TInput>(ConsulTallyCall<TInput, TResult> call)
    {
        ArgumentNullException.ThrowIfNull(call);

        if (Error is not null)
        {
            call.Fail(Error);
            return;
        }

        call.Complete(Result);
    }
}
