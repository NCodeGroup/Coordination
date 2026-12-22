// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.RegularExpressions;
using NCode.Coordination.Consul.Wire;

namespace NCode.Coordination.Consul.Server;

/// <summary>
/// The checks every Consul operation makes before it sends a request.
/// </summary>
internal static partial class ConsulCall
{
    /// <summary>
    /// The extension that sets a session's lock delay, which only the opening of a session honors.
    /// </summary>
    public const string LockDelayExtension = "consul.lock-delay";

    /// <summary>
    /// The longest lock delay, in milliseconds, that Consul takes: 60 seconds.
    /// </summary>
    public const long MaxLockDelayMilliseconds = 60_000;

    /// <summary>
    /// The milliseconds of a second.
    /// </summary>
    private const long MillisecondsPerSecond = 1_000;

    /// <summary>
    /// Gets the message that refuses a value longer than the largest value.
    /// </summary>
    public static string ValueTooLongMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"A value has at most {CoordinationLimits.MaxValueLength:N0} bytes."
        );

    /// <summary>
    /// Gets the message that refuses a lock delay that isn't one Consul takes.
    /// </summary>
    public static string LockDelayMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"The extension '{LockDelayExtension}' takes a whole number of milliseconds or seconds, such as 500ms or 15s, from 0 to {MaxLockDelayMilliseconds / MillisecondsPerSecond} seconds."
        );

    /// <summary>
    /// Gets the pattern of a lock delay: up to five digits followed by <c>ms</c> or <c>s</c>.
    /// </summary>
    [GeneratedRegex(@"^(?<amount>[0-9]{1,5})(?<unit>ms|s)\z")]
    private static partial Regex LockDelayPattern { get; }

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
    /// Checks the cancellation token and the options of a session's opening, and returns the lock delay that they set.
    /// </summary>
    /// <param name="options">The options of the opening, or null for the defaults.</param>
    /// <param name="cancellationToken">The token that cancels the opening.</param>
    /// <returns>
    /// The lock delay as Consul's JSON writes it: its milliseconds followed by <c>ms</c>, or <c>0s</c>, which turns the
    /// delay off, when the options set none.
    /// </returns>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    /// <exception cref="ArgumentException">
    /// The lock delay is not a whole number of milliseconds or seconds from 0 to 60 seconds.
    /// </exception>
    /// <exception cref="CoordinationException">
    /// The options hold another extension, with code <c>unsupported</c> and the outcome known.
    /// </exception>
    public static string LockDelayOf(OperationOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var delay = ConsulSessionCreateRequest.NoLockDelay;
        if (options is null)
        {
            return delay;
        }

        foreach (var extension in options.Extensions)
        {
            if (!string.Equals(extension.Key, LockDelayExtension, StringComparison.Ordinal))
            {
                throw Refuse(extension.Key);
            }

            delay = ReadLockDelay(extension.Value)
                ?? throw new ArgumentException(LockDelayMessage, nameof(options));
        }

        return delay;
    }

    /// <summary>
    /// Checks that a value is no longer than the largest value.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The name of the parameter that holds the value.</param>
    /// <exception cref="ArgumentException">
    /// The value is longer than <see cref="CoordinationLimits.MaxValueLength"/> bytes.
    /// </exception>
    public static void CheckValue(ReadOnlyMemory<byte> value, string paramName)
    {
        if (value.Length > CoordinationLimits.MaxValueLength)
        {
            throw new ArgumentException(ValueTooLongMessage, paramName);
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
            $"The Consul provider doesn't honor the option extension '{name}' on this operation."
        );

        return new CoordinationException(
            CoordinationErrorCodes.Unsupported,
            outcomeUnknown: false,
            message
        );
    }

    /// <summary>
    /// Reads a lock delay and writes it as Consul's JSON does.
    /// </summary>
    /// <param name="value">The value of the extension, such as <c>500ms</c> or <c>15s</c>.</param>
    /// <returns>
    /// The lock delay's milliseconds followed by <c>ms</c>, or null when the value is not a whole number of
    /// milliseconds or seconds from 0 to 60 seconds.
    /// </returns>
    private static string? ReadLockDelay(string value)
    {
        var match = LockDelayPattern.Match(value);
        if (match.Success)
        {
            var amount = long.Parse(
                match.Groups["amount"].ValueSpan,
                NumberStyles.None,
                CultureInfo.InvariantCulture
            );
            var inSeconds = match.Groups["unit"].ValueSpan is "s";
            var milliseconds = inSeconds ? amount * MillisecondsPerSecond : amount;
            if (milliseconds <= MaxLockDelayMilliseconds)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{milliseconds}ms");
            }
        }

        return null;
    }
}
