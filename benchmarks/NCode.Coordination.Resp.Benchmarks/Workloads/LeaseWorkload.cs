// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Resp.Benchmarks.Measurement;

namespace NCode.Coordination.Resp.Benchmarks.Workloads;

/// <summary>
/// Acquires and releases a lease of each worker's own, bound to the worker's session, as a refresh lease does.
/// </summary>
internal sealed class LeaseWorkload : IWorkload
{
    /// <inheritdoc />
    public string Name => "lease";

    /// <inheritdoc />
    public async ValueTask<WorkloadResult> RunAsync(
        IServiceProvider services,
        LoadSettings settings,
        CancellationToken cancellationToken
    )
    {
        var sessionService = services.GetRequiredService<ISessionService>();
        var leases = services.GetRequiredService<ILeaseService>();
        var keyspace = WorkloadState.CreateKeyspace();
        var timeToLive = WorkloadState.CreateTimeToLive(settings);

        var sessions = new SessionGrant?[settings.Concurrency];
        try
        {
            for (var worker = 0; worker < sessions.Length; worker++)
            {
                sessions[worker] = await sessionService.OpenAsync(
                    keyspace,
                    timeToLive,
                    null,
                    cancellationToken
                );
            }

            var load = await LoadRunner.RunAsync(
                settings,
                async (worker, _, ct) =>
                {
                    var session = sessions[worker]
                        ?? throw new InvalidOperationException("The worker has no session.");

                    var result = await leases.TryAcquireAsync(
                        keyspace.CreateKey("lease", (long)worker),
                        LeaseTerms.ForSession(session.Id),
                        null,
                        ct
                    );

                    if (!result.IsAcquired || result.Grant is not { } grant)
                    {
                        throw new InvalidOperationException($"The lease was {result.Status}.");
                    }

                    if (!await leases.ReleaseAsync(grant, null, ct))
                    {
                        throw new InvalidOperationException("The lease was not released.");
                    }
                },
                cancellationToken
            );

            return new WorkloadResult(load, null);
        }
        finally
        {
            foreach (var session in sessions)
            {
                if (session is not null)
                {
                    await sessionService.CloseAsync(session.Id, null, CancellationToken.None);
                }
            }
        }
    }
}
