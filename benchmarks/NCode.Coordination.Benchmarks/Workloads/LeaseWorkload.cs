// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;
using NCode.Coordination.Benchmarks.Measurement;

namespace NCode.Coordination.Benchmarks.Workloads;

/// <summary>
/// Acquires and releases a lease of each worker's own, bound to the worker's session, as a refresh lease does.
/// </summary>
internal sealed class LeaseWorkload : IWorkload
{
    /// <inheritdoc />
    public string Name => BenchmarkWorkloadNames.Lease;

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

                    var resource = keyspace.CreateKey("lease", (long)worker);
                    var terms = LeaseTerms.ForSession(session.Id);
                    var result = await leases.TryAcquireAsync(resource, terms, null, ct);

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
                    try
                    {
                        await sessionService.CloseAsync(session.Id, null, CancellationToken.None);
                    }
                    catch (CoordinationException)
                    {
                        // The session's time to live ends it; closing the rest matters more than this failure.
                    }
                }
            }
        }
    }
}
