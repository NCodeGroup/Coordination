// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using NCode.Coordination.Consul;
using NCode.Coordination.Consul.Keys;
using NCode.Coordination.Consul.Server;

namespace NCode.Coordination;

/// <summary>
/// Adds the Consul provider to an application's coordination builder.
/// </summary>
// ADR-1003 rule 3 and ADR-1039 rule 2.
public static class ConsulCoordinationBuilderExtensions
{
    /// <summary>
    /// The name of the Consul provider, which a host's binding names.
    /// </summary>
    public const string ProviderName = ConsulProvider.Name;

    /// <summary>
    /// The message that refuses options that set no address.
    /// </summary>
    internal const string NoAddressMessage =
        "Set ConsulProviderOptions.Address to the address of a Consul agent.";

    /// <summary>
    /// The message that refuses options whose profile is null.
    /// </summary>
    internal const string NoProfileMessage =
        "Set ConsulProviderOptions.Profile to a profile, such as ConsulProfiles.Cluster.";

    /// <summary>
    /// The greatest length of the token.
    /// </summary>
    private const int MaxTokenLength = 256;

    /// <summary>
    /// The greatest length of the datacenter.
    /// </summary>
    private const int MaxDatacenterLength = 64;

    /// <summary>
    /// The least value of <see cref="ConsulProviderOptions.MaxResponseBytes"/>.
    /// </summary>
    private const int MinMaxBytes = 1_024;

    /// <summary>
    /// The least value of <see cref="ConsulProviderOptions.MaxConflictAttempts"/>.
    /// </summary>
    private const int MinConflictAttempts = 1;

    /// <summary>
    /// The greatest value of <see cref="ConsulProviderOptions.MaxConflictAttempts"/>.
    /// </summary>
    private const int MaxConflictAttempts = 100;

    /// <summary>
    /// The least value of <see cref="ConsulProviderOptions.MessagesPerTopic"/>.
    /// </summary>
    private const int MinMessagesPerTopic = 1;

    /// <summary>
    /// The greatest value of <see cref="ConsulProviderOptions.MessagesPerTopic"/>.
    /// </summary>
    private const int MaxMessagesPerTopic = 64;

    /// <summary>
    /// Gets the least value of <see cref="ConsulProviderOptions.RequestTimeout"/>, which is included.
    /// </summary>
    private static TimeSpan MinRequestTimeout { get; } = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// Gets the greatest value of <see cref="ConsulProviderOptions.RequestTimeout"/>, which is excluded.
    /// </summary>
    private static TimeSpan MaxRequestTimeout { get; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets the least value of <see cref="ConsulProviderOptions.SweepInterval"/>, which is included.
    /// </summary>
    private static TimeSpan MinSweepInterval { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets the greatest value of <see cref="ConsulProviderOptions.SweepInterval"/>, which is included.
    /// </summary>
    private static TimeSpan MaxSweepInterval { get; } = TimeSpan.FromHours(1);

    // The messages follow the bounds they name, since static properties are set in the order they are written.
    /// <summary>
    /// Gets the message that refuses a request timeout outside its range.
    /// </summary>
    internal static string RequestTimeoutMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.RequestTimeout is at least {MinRequestTimeout.TotalMilliseconds} millisecond and less than {MaxRequestTimeout.TotalHours} hour."
        );

    /// <summary>
    /// Gets the message that refuses an answer size limit below its least value.
    /// </summary>
    internal static string MaxResponseBytesMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.MaxResponseBytes is at least {MinMaxBytes:N0}."
        );

    /// <summary>
    /// Gets the message that refuses a number of conflict attempts outside its range.
    /// </summary>
    internal static string MaxConflictAttemptsMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.MaxConflictAttempts is {MinConflictAttempts} to {MaxConflictAttempts}."
        );

    /// <summary>
    /// Gets the message that refuses a number of messages per topic outside its range.
    /// </summary>
    internal static string MessagesPerTopicMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.MessagesPerTopic is {MinMessagesPerTopic} to {MaxMessagesPerTopic}."
        );

    /// <summary>
    /// Gets the message that refuses a token that is too long or holds a character that is not printable ASCII.
    /// </summary>
    internal static string TokenMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.Token is 1 to {MaxTokenLength} printable ASCII characters with no space."
        );

    /// <summary>
    /// Gets the message that refuses a datacenter that is empty, too long or holds a character outside its set.
    /// </summary>
    internal static string DatacenterMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.Datacenter is 1 to {MaxDatacenterLength} letters, digits, '-' and '_'."
        );

    /// <summary>
    /// Gets the message that refuses a sweep interval outside its range.
    /// </summary>
    internal static string SweepIntervalMessage { get; } =
        string.Create(
            CultureInfo.InvariantCulture,
            $"ConsulProviderOptions.SweepInterval is at least {MinSweepInterval.TotalSeconds} second and at most {MaxSweepInterval.TotalHours} hour, or Timeout.InfiniteTimeSpan to turn the sweep off."
        );

    extension(ICoordinationBuilder builder)
    {
        /// <summary>
        /// Adds the provider that keeps primitives in a Consul datacenter, through its HTTP API; the host binds it by
        /// <see cref="ProviderName"/>. The provider connects on first use.
        /// </summary>
        /// <param name="configure">Sets the address of a Consul agent, and optionally the token, the datacenter, the
        /// key prefix, the profile and the other settings.</param>
        /// <returns>The builder, for chaining.</returns>
        /// <exception cref="ArgumentNullException">The builder or <paramref name="configure"/> is null, or the
        /// profile is null.</exception>
        /// <exception cref="ArgumentException">No address is set, the address is not valid, the token is not valid,
        /// or the key prefix is not valid.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The datacenter is not valid, the request timeout is less
        /// than one millisecond or one hour or more, the answer size limit is less than 1,024, the number of conflict
        /// attempts is not 1 to 100, the number of messages per topic is not 1 to 64, or the sweep interval is less
        /// than one second or more than one hour and not infinite.</exception>
        public ICoordinationBuilder AddConsulProvider(Action<ConsulProviderOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);

            var options = new ConsulProviderOptions();
            configure(options);

            var address = CheckAddress(options.Address, nameof(configure));
            var token = CheckToken(options.Token, nameof(configure));
            var datacenter = CheckDatacenter(options.Datacenter, nameof(configure));

            if (!ConsulKeys.IsValidPrefix(options.KeyPrefix))
            {
                throw new ArgumentException(ConsulKeys.PrefixMessage, nameof(configure));
            }

            var profile = options.Profile
                ?? throw new ArgumentNullException(nameof(configure), NoProfileMessage);

            var settings = new ConsulSettings(address, options.KeyPrefix)
            {
                Token = token,
                Datacenter = datacenter,
                RequestTimeout = CheckRequestTimeout(options.RequestTimeout, nameof(configure)),
                MaxResponseBytes = CheckMaxResponseBytes(
                    options.MaxResponseBytes,
                    nameof(configure)
                ),
                MaxConflictAttempts = CheckMaxConflictAttempts(
                    options.MaxConflictAttempts,
                    nameof(configure)
                ),
                MessagesPerTopic = CheckMessagesPerTopic(
                    options.MessagesPerTopic,
                    nameof(configure)
                ),
                SweepInterval = CheckSweepInterval(options.SweepInterval, nameof(configure)),
                AllowUnencryptedConnections = options.AllowUnencryptedConnections,
            };
            var httpClientFactory = options.HttpClient;

            return builder.AddProvider(services =>
            {
                ConsulTransport transport;
                if (httpClientFactory is null)
                {
                    transport = ConsulTransport.Create();
                }
                else
                {
                    var hostClient = httpClientFactory(services);
                    transport = ConsulTransport.FromHostClient(hostClient);
                }

                var host = ConsulHostServices.From(services);

                return new ConsulProvider(transport, profile, settings, host);
            });
        }
    }

    /// <summary>
    /// Checks that the address is set and valid, and normalizes it.
    /// </summary>
    /// <param name="address">The address that the host configured.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The normalized address.</returns>
    /// <exception cref="ArgumentException">There is no address or it is not valid.</exception>
    private static Uri CheckAddress(Uri? address, string paramName)
    {
        if (address is null)
        {
            throw new ArgumentException(NoAddressMessage, paramName);
        }

        return ConsulAddress.Check(address, paramName);
    }

    /// <summary>
    /// Checks that the token, when there is one, is 1 to 256 printable ASCII characters with no space.
    /// </summary>
    /// <param name="token">The token that the host configured.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The token, or null when the host set none or an empty one.</returns>
    /// <exception cref="ArgumentException">The token is not valid.</exception>
    private static string? CheckToken(string? token, string paramName)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        if (token.Length > MaxTokenLength)
        {
            throw new ArgumentException(TokenMessage, paramName);
        }

        foreach (var character in token)
        {
            if (character < '\u0021' || character > '\u007E')
            {
                throw new ArgumentException(TokenMessage, paramName);
            }
        }

        return token;
    }

    /// <summary>
    /// Checks that the datacenter, when there is one, is 1 to 64 letters, digits, '-' and '_'.
    /// </summary>
    /// <param name="datacenter">The datacenter that the host configured.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The datacenter, or null when the host set none.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The datacenter is not valid.</exception>
    private static string? CheckDatacenter(string? datacenter, string paramName)
    {
        if (datacenter is null)
        {
            return null;
        }

        if (datacenter.Length == 0 || datacenter.Length > MaxDatacenterLength)
        {
            throw new ArgumentOutOfRangeException(paramName, datacenter, DatacenterMessage);
        }

        foreach (var character in datacenter)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
            {
                throw new ArgumentOutOfRangeException(paramName, datacenter, DatacenterMessage);
            }
        }

        return datacenter;
    }

    /// <summary>
    /// Checks that the request timeout is at least one millisecond and less than one hour.
    /// </summary>
    /// <param name="value">The timeout.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The timeout.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The timeout is out of range.</exception>
    private static TimeSpan CheckRequestTimeout(TimeSpan value, string paramName)
    {
        if (value < MinRequestTimeout || value >= MaxRequestTimeout)
        {
            throw new ArgumentOutOfRangeException(paramName, value, RequestTimeoutMessage);
        }

        return value;
    }

    /// <summary>
    /// Checks that the answer size limit is at least 1,024.
    /// </summary>
    /// <param name="value">The limit.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The limit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The limit is below its least value.</exception>
    private static int CheckMaxResponseBytes(int value, string paramName)
    {
        if (value < MinMaxBytes)
        {
            throw new ArgumentOutOfRangeException(paramName, value, MaxResponseBytesMessage);
        }

        return value;
    }

    /// <summary>
    /// Checks that the number of conflict attempts is 1 to 100.
    /// </summary>
    /// <param name="value">The number of attempts.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The number of attempts.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is out of range.</exception>
    private static int CheckMaxConflictAttempts(int value, string paramName)
    {
        if (value < MinConflictAttempts || value > MaxConflictAttempts)
        {
            throw new ArgumentOutOfRangeException(paramName, value, MaxConflictAttemptsMessage);
        }

        return value;
    }

    /// <summary>
    /// Checks that the number of messages per topic is 1 to 64.
    /// </summary>
    /// <param name="value">The number of messages.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The number of messages.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The number is out of range.</exception>
    private static int CheckMessagesPerTopic(int value, string paramName)
    {
        if (value < MinMessagesPerTopic || value > MaxMessagesPerTopic)
        {
            throw new ArgumentOutOfRangeException(paramName, value, MessagesPerTopicMessage);
        }

        return value;
    }

    /// <summary>
    /// Checks that the sweep interval is at least one second and at most one hour, or infinite.
    /// </summary>
    /// <param name="value">The interval.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The interval.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The interval is out of range.</exception>
    private static TimeSpan CheckSweepInterval(TimeSpan value, string paramName)
    {
        if (value == Timeout.InfiniteTimeSpan)
        {
            return value;
        }

        if (value < MinSweepInterval || value > MaxSweepInterval)
        {
            throw new ArgumentOutOfRangeException(paramName, value, SweepIntervalMessage);
        }

        return value;
    }
}
