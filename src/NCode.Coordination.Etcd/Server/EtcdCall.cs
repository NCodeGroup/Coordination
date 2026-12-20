// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

namespace NCode.Coordination.Etcd.Server;

/// <summary>
/// The checks every etcd operation makes before it sends a request.
/// </summary>
internal static class EtcdCall
{
    /// <summary>
    /// Gets the message that refuses a value longer than <see cref="CoordinationLimits.MaxValueLength"/> bytes.
    /// </summary>
    public static string ValueTooLongMessage { get; } =
        $"A value has at most {CoordinationLimits.MaxValueLength} bytes.";

    /// <summary>
    /// Checks the cancellation token and the options of an operation.
    /// </summary>
    /// <param name="options">The options of the operation, or null for the defaults.</param>
    /// <param name="cancellationToken">The token that cancels the operation.</param>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">
    /// The options hold an extension, which the etcd provider never honors.
    /// </exception>
    public static void Check(OperationOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (options?.Extensions.Count > 0)
        {
            var name = options.Extensions.Keys.First();
            throw new CoordinationException(
                CoordinationErrorCodes.Unsupported,
                outcomeUnknown: false,
                $"The etcd provider honors no option extension, and '{name}' was given."
            );
        }
    }

    /// <summary>
    /// Checks that a value is no longer than the largest value.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The name of the parameter that holds the value.</param>
    /// <exception cref="ArgumentException">The value is longer than <see cref="CoordinationLimits.MaxValueLength"/> bytes.</exception>
    public static void CheckValue(ReadOnlyMemory<byte> value, string paramName)
    {
        if (value.Length > CoordinationLimits.MaxValueLength)
        {
            throw new ArgumentException(ValueTooLongMessage, paramName);
        }
    }
}
