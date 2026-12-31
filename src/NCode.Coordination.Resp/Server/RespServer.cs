// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using StackExchange.Redis;

namespace NCode.Coordination.Resp.Server;

/// <summary>
/// The seam between the provider and its server: every call to the server goes through it, and every failure of the
/// client leaves it as a <see cref="CoordinationException"/>.
/// </summary>
/// <param name="connection">The connection of the provider to its server.</param>
/// <exception cref="ArgumentNullException">The connection is null.</exception>
internal class RespServer(RespConnection connection)
{
    /// <summary>
    /// Parses the text of an <c>INFO</c> reply.
    /// </summary>
    /// <param name="text">The text of the reply, with one <c>field:value</c> pair per line and <c>#</c> section headers.</param>
    /// <returns>The <c>field:value</c> pairs of the text, by field name.</returns>
    /// <exception cref="ArgumentNullException">The text is null.</exception>
    public static IReadOnlyDictionary<string, string> ParseInfo(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator < 0)
            {
                continue;
            }

            fields[line[..separator]] = line[(separator + 1)..];
        }

        return fields;
    }

    /// <summary>
    /// Gets the connection of the provider to its server.
    /// </summary>
    private RespConnection Connection { get; } =
        connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>
    /// Runs a script on the server.
    /// </summary>
    /// <param name="script">The script.</param>
    /// <param name="keys">The keys that the script reads or writes.</param>
    /// <param name="arguments">The arguments of the script.</param>
    /// <param name="cancellationToken">A token that cancels the wait for the reply.</param>
    /// <returns>The result of the script.</returns>
    /// <exception cref="ArgumentNullException">The script, the keys or the arguments are null.</exception>
    /// <exception cref="ArgumentException">
    /// The keys are empty: a service such as ElastiCache Serverless refuses a script that declares no key.
    /// </exception>
    /// <exception cref="CoordinationException">The call failed; the exception says whether it may have taken effect.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled; a call already handed to the client may still take effect.</exception>
    public async ValueTask<RedisResult> EvaluateAsync(
        RespScript script,
        RedisKey[] keys,
        RedisValue[] arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(arguments);
        if (keys.Length == 0)
        {
            throw new ArgumentException(
                "A script declares at least one key: a service such as ElastiCache Serverless refuses a script that declares none.",
                nameof(keys)
            );
        }

        var multiplexer = await Connection.GetAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var database = multiplexer.GetDatabase();

            // The overload that takes the script's text goes through the client's script cache (ADR-1023 rule 2).
            return await database
                .ScriptEvaluateAsync(script.Text, keys, arguments)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (RespFailures.IsClientFailure(e))
        {
            throw RespFailures.Translate(e, isScript: true);
        }
    }

    /// <summary>
    /// Reads a section of the server's <c>INFO</c>, which the client sends as a command of its own: a service such as
    /// ElastiCache Serverless refuses <c>INFO</c> inside a script, and the client refuses it as a raw command unless
    /// it is in admin mode.
    /// </summary>
    /// <param name="section">The name of the section, such as <c>server</c>.</param>
    /// <param name="cancellationToken">A token that cancels the wait for the reply.</param>
    /// <returns>The text of the section, or null when the server sends none.</returns>
    /// <exception cref="ArgumentException">The section is empty or white space.</exception>
    /// <exception cref="CoordinationException">The call failed; the exception says whether it may have taken effect.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    public async ValueTask<string?> InfoAsync(string section, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(section);

        var multiplexer = await Connection.GetAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // A cluster answers INFO from any node, and a server it already reaches answers fastest.
            var servers = multiplexer.GetServers();
            var server = Array.Find(servers, candidate => candidate.IsConnected);
            server ??= servers.Length > 0 ? servers[0] : null;
            if (server is null)
            {
                return null;
            }

            return await server
                .InfoRawAsync(section)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (RespFailures.IsClientFailure(e))
        {
            throw RespFailures.Translate(e, isScript: false);
        }
    }

    /// <summary>
    /// Runs a single command on the server.
    /// </summary>
    /// <param name="command">The name of the command.</param>
    /// <param name="arguments">The arguments of the command.</param>
    /// <param name="cancellationToken">A token that cancels the wait for the reply.</param>
    /// <returns>The reply of the server.</returns>
    /// <exception cref="ArgumentNullException">The command or the arguments are null.</exception>
    /// <exception cref="ArgumentException">The command is empty or white space.</exception>
    /// <exception cref="CoordinationException">The call failed; the exception says whether it may have taken effect.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled; a call already handed to the client may still take effect.</exception>
    public async ValueTask<RedisResult> ExecuteAsync(
        string command,
        object[] arguments,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(arguments);

        var multiplexer = await Connection.GetAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var database = multiplexer.GetDatabase();

            return await database
                .ExecuteAsync(command, arguments)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (RespFailures.IsClientFailure(e))
        {
            throw RespFailures.Translate(e, isScript: false);
        }
    }
}
