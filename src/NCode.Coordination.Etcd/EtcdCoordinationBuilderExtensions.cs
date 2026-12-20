// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using NCode.Coordination.Etcd;
using NCode.Coordination.Etcd.Keys;
using NCode.Coordination.Etcd.Server;

namespace NCode.Coordination;

/// <summary>
/// Adds the etcd provider to an application's coordination builder.
/// </summary>
// ADR-1003 rule 3 and ADR-1047 rule 2.
public static class EtcdCoordinationBuilderExtensions
{
    /// <summary>
    /// The name of the etcd provider, which a host's binding names.
    /// </summary>
    public const string ProviderName = EtcdProvider.Name;

    /// <summary>
    /// The message that refuses options that set no endpoint.
    /// </summary>
    internal const string NoEndpointMessage =
        "Add at least one endpoint to EtcdProviderOptions.Endpoints.";

    /// <summary>
    /// The message that refuses options that set only one of the user name and the password.
    /// </summary>
    internal const string CredentialsMessage =
        "Set both or neither of EtcdProviderOptions.UserName and EtcdProviderOptions.Password.";

    /// <summary>
    /// The message that refuses a request timeout outside its range.
    /// </summary>
    internal const string RequestTimeoutMessage =
        "EtcdProviderOptions.RequestTimeout is at least one millisecond and less than one hour.";

    /// <summary>
    /// The message that refuses a request size limit below its least value.
    /// </summary>
    internal const string MaxRequestBytesMessage =
        "EtcdProviderOptions.MaxRequestBytes is at least 1,024.";

    /// <summary>
    /// The message that refuses an answer size limit below its least value.
    /// </summary>
    internal const string MaxResponseBytesMessage =
        "EtcdProviderOptions.MaxResponseBytes is at least 1,024.";

    /// <summary>
    /// The least value of <see cref="EtcdProviderOptions.MaxRequestBytes"/> and
    /// <see cref="EtcdProviderOptions.MaxResponseBytes"/>.
    /// </summary>
    private const int MinMaxBytes = 1_024;

    /// <summary>
    /// The least value of <see cref="EtcdProviderOptions.RequestTimeout"/>, which is included.
    /// </summary>
    private static TimeSpan MinRequestTimeout { get; } = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// The greatest value of <see cref="EtcdProviderOptions.RequestTimeout"/>, which is excluded.
    /// </summary>
    private static TimeSpan MaxRequestTimeout { get; } = TimeSpan.FromHours(1);

    extension(ICoordinationBuilder builder)
    {
        /// <summary>
        /// Adds the provider that keeps every primitive in an etcd cluster, through its JSON gateway; the host binds it
        /// by <see cref="ProviderName"/>. The provider connects on first use.
        /// </summary>
        /// <param name="configure">Sets at least one endpoint, and optionally the user, the key prefix, the profile and
        /// the other settings.</param>
        /// <returns>The builder, for chaining.</returns>
        /// <exception cref="ArgumentNullException">The builder or <paramref name="configure"/> is null, or the
        /// profile is null.</exception>
        /// <exception cref="ArgumentException">No endpoint is set, an endpoint is not valid, only one of the user name
        /// and the password is set, or the key prefix is not valid.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The request timeout is less than one millisecond or one hour
        /// or more, or the request or answer size limit is less than 1,024.</exception>
        public ICoordinationBuilder AddEtcdProvider(Action<EtcdProviderOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);

            var options = new EtcdProviderOptions();
            configure(options);

            var endpoints = CheckEndpoints(options.Endpoints, nameof(configure));
            var credentials = CheckCredentials(
                options.UserName,
                options.Password,
                nameof(configure)
            );

            if (!EtcdKeys.IsValidPrefix(options.KeyPrefix))
            {
                throw new ArgumentException(EtcdKeys.PrefixMessage, nameof(configure));
            }

            var profile = options.Profile;
            ArgumentNullException.ThrowIfNull(profile);

            var settings = new EtcdSettings(endpoints, options.KeyPrefix)
            {
                RequestTimeout = CheckRequestTimeout(options.RequestTimeout, nameof(configure)),
                MaxRequestBytes = CheckMaxRequestBytes(options.MaxRequestBytes, nameof(configure)),
                MaxResponseBytes = CheckMaxResponseBytes(
                    options.MaxResponseBytes,
                    nameof(configure)
                ),
                AllowUnencryptedConnections = options.AllowUnencryptedConnections,
            };
            var httpClientFactory = options.HttpClient;

            return builder.AddProvider(services =>
            {
                EtcdTransport transport;
                if (httpClientFactory is null)
                {
                    transport = EtcdTransport.Create();
                }
                else
                {
                    var hostClient = httpClientFactory(services);
                    transport = EtcdTransport.FromHostClient(hostClient);
                }

                var time =
                    services.GetService(typeof(TimeProvider)) as TimeProvider
                    ?? TimeProvider.System;

                return new EtcdProvider(transport, profile, settings, credentials, time);
            });
        }
    }

    /// <summary>
    /// Checks that there is an endpoint and that each is valid, and normalizes them.
    /// </summary>
    /// <param name="endpoints">The endpoints that the host configured.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The normalized endpoints.</returns>
    /// <exception cref="ArgumentException">There is no endpoint or an endpoint is not valid.</exception>
    private static ImmutableArray<Uri> CheckEndpoints(
        IReadOnlyList<Uri> endpoints,
        string paramName
    )
    {
        if (endpoints.Count == 0)
        {
            throw new ArgumentException(NoEndpointMessage, paramName);
        }

        return [.. endpoints.Select(endpoint => EtcdEndpoints.Check(endpoint, paramName))];
    }

    /// <summary>
    /// Checks that the user name and the password are both set or both unset.
    /// </summary>
    /// <param name="userName">The user name that the host configured.</param>
    /// <param name="password">The password that the host configured.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The credentials, or null when the host set neither.</returns>
    /// <exception cref="ArgumentException">Only one of the user name and the password is set.</exception>
    private static EtcdCredentials? CheckCredentials(
        string? userName,
        string? password,
        string paramName
    )
    {
        if (string.IsNullOrEmpty(userName) && string.IsNullOrEmpty(password))
        {
            return null;
        }

        if (string.IsNullOrEmpty(userName) || string.IsNullOrEmpty(password))
        {
            throw new ArgumentException(CredentialsMessage, paramName);
        }

        return new EtcdCredentials(userName, password);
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
    /// Checks that the request size limit is at least 1,024.
    /// </summary>
    /// <param name="value">The limit.</param>
    /// <param name="paramName">The name of the argument to report.</param>
    /// <returns>The limit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The limit is below its least value.</exception>
    private static int CheckMaxRequestBytes(int value, string paramName)
    {
        if (value < MinMaxBytes)
        {
            throw new ArgumentOutOfRangeException(paramName, value, MaxRequestBytesMessage);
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
}
