// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NCode.Coordination.Resp;
using NCode.Coordination.Resp.Server;
using StackExchange.Redis;

namespace NCode.Coordination;

/// <summary>
/// Adds the RESP provider to an application's coordination builder.
/// </summary>
public static class RespCoordinationBuilderExtensions
{
    /// <summary>
    /// The name of the RESP provider, which a host's binding names.
    /// </summary>
    public const string ProviderName = "resp";

    extension(ICoordinationBuilder builder)
    {
        /// <summary>
        /// Adds the provider that keeps every primitive on a RESP server, Valkey or Garnet; the host binds it by
        /// <see cref="ProviderName"/>. The provider connects on first use.
        /// </summary>
        /// <param name="configure">Sets exactly one of <see cref="RespProviderOptions.Configuration"/> and
        /// <see cref="RespProviderOptions.Connection"/>, and optionally the profile, the check interval and whether a connection
        /// without TLS is allowed.</param>
        /// <returns>The builder, for chaining.</returns>
        /// <exception cref="ArgumentNullException">The builder or <paramref name="configure"/> is null, or the
        /// profile is null.</exception>
        /// <exception cref="ArgumentException">Not exactly one of the configuration and the connection is
        /// set.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The check interval is less than one millisecond, or one
        /// hour or more.</exception>
        public ICoordinationBuilder AddRespProvider(Action<RespProviderOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(configure);

            var options = new RespProviderOptions();
            configure(options);

            var configuration = options.Configuration;
            var factory = options.Connection;
            var profile = options.Profile;
            var allowUnencrypted = options.AllowUnencryptedConnections;

            async Task<IConnectionMultiplexer> StartConnectAsync(
                CancellationToken cancellationToken
            )
            {
                cancellationToken.ThrowIfCancellationRequested();

                ArgumentException.ThrowIfNullOrWhiteSpace(configuration);

                if (!allowUnencrypted)
                {
                    RespTransport.Check(configuration);
                }

                return await ConnectionMultiplexer
                    .ConnectAsync(configuration)
                    .ConfigureAwait(false);
            }

            Func<IServiceProvider, RespConnection> createConnection;
            if (factory is not null && string.IsNullOrWhiteSpace(configuration))
            {
                createConnection = services => new RespConnection(
                    _ =>
                    {
                        var multiplexer = factory(services);
                        if (!allowUnencrypted)
                        {
                            RespTransport.Check(multiplexer.Configuration);
                        }

                        return ValueTask.FromResult(multiplexer);
                    },
                    owned: false
                );
            }
            else if (factory is null && !string.IsNullOrWhiteSpace(configuration))
            {
                createConnection = _ => new RespConnection(
                    ct => RespConnection.ConnectOwnedAsync(StartConnectAsync, ct),
                    owned: true
                );
            }
            else
            {
                throw new ArgumentException(
                    "Set exactly one of RespProviderOptions.Configuration and RespProviderOptions.Connection.",
                    nameof(configure)
                );
            }

            ArgumentNullException.ThrowIfNull(profile);

            var checkInterval = options.CheckInterval;
            if (
                checkInterval < TimeSpan.FromMilliseconds(1)
                || checkInterval >= TimeSpan.FromHours(1)
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(configure),
                    checkInterval,
                    "RespProviderOptions.CheckInterval is at least one millisecond and less than one hour."
                );
            }

            return builder.AddProvider(services =>
            {
                var connection = createConnection(services);
                var loggerFactory =
                    services.GetService(typeof(ILoggerFactory)) as ILoggerFactory
                    ?? NullLoggerFactory.Instance;
                return new RespProvider(connection, profile, checkInterval, loggerFactory);
            });
        }
    }
}
