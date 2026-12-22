// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The checks every Consul operation makes before it sends a request.
/// </summary>
internal static class ConsulCall
{
    /// <summary>
    /// Checks the cancellation token and the options of an operation.
    /// </summary>
    /// <param name="options">The options of the operation, or null for the defaults.</param>
    /// <param name="cancellationToken">The token that cancels the operation.</param>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="CoordinationException">
    /// The options hold an extension, which the operations of these primitives never honor, with code
    /// <c>unsupported</c> and the outcome known.
    /// </exception>
    public static void Check(OperationOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (options is null)
        {
            return;
        }

        // The first extension names the refusal; one is enough to refuse the operation.
        using var extensions = options.Extensions.GetEnumerator();
        if (extensions.MoveNext())
        {
            throw Refuse(extensions.Current.Key);
        }
    }

    /// <summary>
    /// Creates the failure that refuses an option extension.
    /// </summary>
    /// <param name="name">The name of the extension.</param>
    /// <returns>An unsupported failure whose outcome is known.</returns>
    private static CoordinationException Refuse(string name)
    {
        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"The Consul provider honors no option extension on this operation, and '{name}' was given."
        );

        return new CoordinationException(
            CoordinationErrorCodes.Unsupported,
            outcomeUnknown: false,
            message
        );
    }
}
