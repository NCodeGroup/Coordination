// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Text;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Answers each request with the next answer a test queued, and records the URI and the body of each request, so a
/// test decides what etcd answers, a watch's stream that stays open included.
/// </summary>
internal sealed class EtcdQueuedHandler : HttpMessageHandler
{
    private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

    private ConcurrentQueue<Func<HttpResponseMessage>> Answers { get; } = new();

    /// <summary>
    /// Gets the URI of each request the handler received, in the order of the requests.
    /// </summary>
    public ConcurrentQueue<Uri?> Uris { get; } = new();

    /// <summary>
    /// Gets the body of each request the handler received, in the order of the requests.
    /// </summary>
    public ConcurrentQueue<string> Bodies { get; } = new();

    /// <summary>
    /// Queues an answer with a status and a body.
    /// </summary>
    /// <param name="status">The status of the answer.</param>
    /// <param name="body">The body of the answer.</param>
    public void Answer(HttpStatusCode status, string body) =>
        Answers.Enqueue(() =>
        {
            var content = new StringContent(body, StrictUtf8, "application/json");
            return new HttpResponseMessage(status) { Content = content };
        });

    /// <summary>
    /// Queues an answer with the status 200 and a body of lines, each ended by a line feed, as a watch's stream that
    /// ends after them.
    /// </summary>
    /// <param name="lines">The lines of the body.</param>
    public void AnswerLines(params IEnumerable<string> lines)
    {
        var body = new StringBuilder();
        foreach (var line in lines)
        {
            body.Append(line).Append('\n');
        }

        var text = body.ToString();
        Answer(HttpStatusCode.OK, text);
    }

    /// <summary>
    /// Queues an answer with the status 200 whose body stays open, as a watch's stream that sends nothing more.
    /// </summary>
    public void AnswerOpen() =>
        Answers.Enqueue(() =>
        {
            var pipe = new Pipe();
            var stream = pipe.Reader.AsStream();
            var content = new StreamContent(stream);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

    /// <summary>
    /// Queues an answer with the status 200 whose body stays open and carries what the test writes, as a watch's stream
    /// that sends each line the test writes to it.
    /// </summary>
    /// <returns>The writer of the body, which the test completes to end the stream.</returns>
    public PipeWriter AnswerWritable()
    {
        var pipe = new Pipe();
        Answers.Enqueue(() =>
        {
            var stream = pipe.Reader.AsStream();
            var content = new StreamContent(stream);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

        return pipe.Writer;
    }

    /// <summary>
    /// Queues a failure to connect.
    /// </summary>
    public void Refuse() =>
        Answers.Enqueue(() =>
            throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")
        );

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Uris.Enqueue(request.RequestUri);
        var bytes = request.Content is { } content
            ? await content.ReadAsByteArrayAsync(cancellationToken)
            : [];
        var body = StrictUtf8.GetString(bytes);
        Bodies.Enqueue(body);

        if (!Answers.TryDequeue(out var answer))
        {
            throw new InvalidOperationException("The test queued no answer for this request.");
        }

        return answer();
    }
}
