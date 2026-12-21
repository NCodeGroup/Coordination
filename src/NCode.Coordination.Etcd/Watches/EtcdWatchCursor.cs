// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Logging;
using NCode.Coordination.Etcd.Logging;
using NCode.Coordination.Etcd.Server;
using NCode.Coordination.Etcd.Wire;

namespace NCode.Coordination.Etcd.Watches;

/// <summary>
/// One watch of a range of keys from a revision: a stream that it opens again from the revision after the last change
/// it delivered whenever the stream breaks, and that a check every interval moves to the next endpoint when it falls
/// behind etcd.
/// </summary>
/// <param name="server">The seam to etcd.</param>
/// <param name="time">The clock that the checks and the pauses between two openings run on.</param>
/// <param name="logger">The logger of the failures the watch goes on from.</param>
/// <param name="range">The keys to watch.</param>
/// <param name="start">The revision to watch from, inclusive.</param>
/// <exception cref="ArgumentNullException">The server, the clock, the logger or the range is null.</exception>
// ADR-1051 rules 2, 5 and 9.
internal sealed class EtcdWatchCursor(
    EtcdServer server,
    TimeProvider time,
    ILogger logger,
    EtcdWatchRange range,
    long start
) : IAsyncDisposable
{
    /// <summary>
    /// The message of the failure of a watch that etcd ended twice in a row, once after the token was renewed.
    /// </summary>
    public const string CanceledMessage =
        EtcdFailures.FailedPrefix
        + "etcd ended the watch, and again after the user authenticated again.";

    /// <summary>
    /// Gets the pause before the watch opens its stream again after an opening that failed or a stream that ended
    /// before its first response.
    /// </summary>
    public static TimeSpan ResumePause { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Determines whether each change of a response carries its key.
    /// </summary>
    /// <param name="events">The changes of the response.</param>
    /// <returns>True when every change carries its key.</returns>
    private static bool HoldKeys(EtcdWatchEvent[] events)
    {
        foreach (var change in events)
        {
            if (change.Kv is not { Key: not null })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The revision that the next stream starts from: one above the last revision that the watch delivered or that a
    /// progress notification reported.
    /// </summary>
    private long next = start;

    /// <summary>
    /// Gets the seam to etcd.
    /// </summary>
    private EtcdServer Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>
    /// Gets the clock that the checks and the pauses run on.
    /// </summary>
    private TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Gets the logger of the failures the watch goes on from.
    /// </summary>
    private ILogger Logger { get; } = logger ?? throw new ArgumentNullException(nameof(logger));

    /// <summary>
    /// Gets the keys to watch.
    /// </summary>
    private EtcdWatchRange Range { get; } = range ?? throw new ArgumentNullException(nameof(range));

    /// <summary>
    /// Gets or sets the open stream, or null when none is open.
    /// </summary>
    private EtcdWatchConnection? Connection { get; set; }

    /// <summary>
    /// Gets or sets the source that stops the open stream's reads, which the check cancels to move the stream.
    /// </summary>
    private CancellationTokenSource? Stop { get; set; }

    /// <summary>
    /// Gets or sets the check of the open stream, stored as a task since the closing awaits it once later.
    /// </summary>
    private Task? Checking { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the next opening waits <see cref="ResumePause"/> first.
    /// </summary>
    private bool Pausing { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether etcd ended the watch with no compacted revision since the last stream
    /// that etcd created, so the user was authenticated again.
    /// </summary>
    private bool Renewed { get; set; }

    /// <summary>
    /// Gets the revision that the next stream starts from.
    /// </summary>
    public long Next => Volatile.Read(ref next);

    /// <summary>
    /// Reads the next changes of the range, opening the stream again as often as it breaks.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the read, the same for every read.</param>
    /// <returns>
    /// The changes of the next response that holds any, or <see cref="EtcdWatchBatch.Resync"/> when etcd compacted
    /// the revision the stream starts from, a response was longer than the limit or a change came without its key,
    /// after which the watch reads nothing more.
    /// </returns>
    /// <exception cref="CoordinationException">
    /// etcd ended the watch twice in a row, or refused it with a failure other than <c>unavailable</c>.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token is canceled.</exception>
    public async ValueTask<EtcdWatchBatch> NextAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Connection is null || Stop is null)
            {
                await OpenAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            EtcdWatchResponse response;
            try
            {
                response = await Connection.ReadAsync(Stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The check stopped the stream and logged why.
                await CloseFailedAsync().ConfigureAwait(false);
                continue;
            }
            catch (CoordinationException exception)
                when (exception.Code == CoordinationErrorCodes.Unavailable)
            {
                Logger.WatchStreamFailed(exception);
                await CloseFailedAsync().ConfigureAwait(false);
                continue;
            }
            catch (CoordinationException exception)
                when (exception.Code == CoordinationErrorCodes.LimitExceeded)
            {
                // A response over the limit can't be read, so the reader reads its keys again and resyncs, as it does
                // after a compaction, and its next stream starts from that read's revision.
                Logger.WatchResponseTooLong(exception);
                await CloseAsync().ConfigureAwait(false);
                return EtcdWatchBatch.Resync;
            }

            Pausing = false;

            if (response.Canceled)
            {
                await CloseAsync().ConfigureAwait(false);
                if (response.CompactRevision > 0)
                {
                    return EtcdWatchBatch.Resync;
                }

                if (Renewed)
                {
                    throw new CoordinationException(
                        CoordinationErrorCodes.Unavailable,
                        false,
                        CanceledMessage
                    );
                }

                // etcd ends a watch whose token it no longer accepts, so the user authenticates again once.
                Renewed = true;
                await Server.AuthenticateAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (response.Created)
            {
                Renewed = false;
            }

            if (response.Events is [.., var last])
            {
                if (!HoldKeys(response.Events))
                {
                    // etcd sends each change with its key, so a change without one can't be read: the reader reads
                    // its keys again and resyncs, as it does after a compaction.
                    Logger.WatchEventUnreadable();
                    await CloseAsync().ConfigureAwait(false);
                    return EtcdWatchBatch.Resync;
                }

                var delivered = last.Kv?.ModRevision ?? 0;
                Advance(delivered + 1);
                return EtcdWatchBatch.Of(response.Events);
            }

            if (!response.Created && response.Header is { Revision: > 0 } header)
            {
                // A response with no event that doesn't answer the creation is a progress notification: every change
                // up to its revision was sent.
                Advance(header.Revision + 1);
            }
        }
    }

    /// <summary>
    /// Closes the open stream and stops its check.
    /// </summary>
    /// <returns>A task that completes once the stream is closed.</returns>
    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Raises the revision that the next stream starts from, never lowering it.
    /// </summary>
    /// <param name="revision">The revision after the last one delivered or reported.</param>
    private void Advance(long revision)
    {
        if (revision > Volatile.Read(ref next))
        {
            Volatile.Write(ref next, revision);
        }
    }

    /// <summary>
    /// Opens the stream on the current endpoint from the next revision, after a pause when the last opening failed or
    /// the last stream gave no response, and starts its check.
    /// </summary>
    /// <param name="cancellationToken">The token that cancels the opening.</param>
    /// <returns>A task that completes once the stream is open, or the opening failed as unavailable.</returns>
    /// <exception cref="CoordinationException">The opening failed with a failure other than <c>unavailable</c>.</exception>
    private async ValueTask OpenAsync(CancellationToken cancellationToken)
    {
        if (Pausing)
        {
            await Task.Delay(ResumePause, Time, cancellationToken).ConfigureAwait(false);
        }

        Pausing = true;
        var request = new EtcdWatchCreateRequest
        {
            Key = Range.Key,
            RangeEnd = Range.RangeEnd,
            StartRevision = Next,
            ProgressNotify = true,
            PrevKv = true,
        };

        try
        {
            Connection = await Server
                .OpenWatchAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CoordinationException exception)
            when (exception.Code == CoordinationErrorCodes.Unavailable)
        {
            Logger.WatchStreamFailed(exception);
            return;
        }

        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Stop = stop;
        Checking = CheckAsync(Connection.Endpoint, stop).AsTask();
    }

    /// <summary>
    /// Closes the open stream, which failed, and moves the next opening to the next endpoint.
    /// </summary>
    /// <returns>A task that completes once the check has stopped.</returns>
    private async ValueTask CloseFailedAsync()
    {
        var endpoint = Connection?.Endpoint;
        await CloseAsync().ConfigureAwait(false);
        if (endpoint is { } index)
        {
            Server.MoveToNextEndpoint(index);
        }
    }

    /// <summary>
    /// Closes the open stream and stops its check.
    /// </summary>
    /// <returns>A task that completes once the check has stopped.</returns>
    private async ValueTask CloseAsync()
    {
        var connection = Connection;
        var stop = Stop;
        var checking = Checking;
        Connection = null;
        Stop = null;
        Checking = null;

        if (stop is not null)
        {
            await stop.CancelAsync().ConfigureAwait(false);
        }

        if (checking is not null)
        {
            await checking.ConfigureAwait(false);
        }

        stop?.Dispose();
        connection?.Dispose();
    }

    /// <summary>
    /// Checks the open stream every interval: reads, on the stream's endpoint, the range's key that changed last at the
    /// next revision or later, and stops the stream when the read fails, or when the stream hasn't delivered the
    /// change that the last read found.
    /// </summary>
    /// <param name="endpoint">The index of the stream's endpoint.</param>
    /// <param name="stop">The source that stops the stream, whose token also stops the check.</param>
    /// <returns>A task that completes once the check has stopped the stream or was stopped.</returns>
    private async ValueTask CheckAsync(int endpoint, CancellationTokenSource stop)
    {
        var token = stop.Token;
        long? owed = null;
        try
        {
            while (true)
            {
                await Task.Delay(Server.Settings.WatchCheckInterval, Time, token)
                    .ConfigureAwait(false);

                var delivered = Next;
                if (owed is { } revision && delivered <= revision)
                {
                    Logger.WatchStreamStalled();
                    await stop.CancelAsync().ConfigureAwait(false);
                    return;
                }

                // etcd counts every key of the range whatever their revisions, so the check reads the key that
                // changed last instead, whose revision the stream owes.
                var request = new EtcdRangeRequest
                {
                    Key = Range.Key,
                    RangeEnd = Range.RangeEnd,
                    Limit = 1,
                    MinModRevision = delivered,
                    KeysOnly = true,
                    SortOrder = EtcdRangeRequest.SortOrders.Descend,
                    SortTarget = EtcdRangeRequest.SortTargets.Mod,
                };

                EtcdRangeResponse response;
                try
                {
                    response = await Server
                        .RangeAtAsync(endpoint, request, token)
                        .ConfigureAwait(false);
                }
                catch (CoordinationException exception)
                {
                    Logger.WatchCheckFailed(exception);
                    await stop.CancelAsync().ConfigureAwait(false);
                    return;
                }

                owed = response.Kvs is [var newest, ..] ? newest.ModRevision : null;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The stream closed, so its check stops.
        }
    }
}
