// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;

namespace NCode.Coordination.Etcd.Tests.Servers;

/// <summary>
/// Answers each request with the next JSON body of a script, so a test decides what etcd answers.
/// </summary>
/// <param name="answers">The bodies to answer with, in the order of the requests.</param>
internal sealed class EtcdScriptedHandler(params IEnumerable<string> answers) : HttpMessageHandler
{
    private static UTF8Encoding StrictUtf8 { get; } = new(false, true);

    private Queue<string> Answers { get; } = new(answers);

    /// <summary>
    /// Gets the URI of each request the handler received, in the order of the requests.
    /// </summary>
    public List<Uri?> Uris { get; } = [];

    /// <summary>
    /// Gets the body of each request the handler received, in the order of the requests.
    /// </summary>
    public List<string> Bodies { get; } = [];

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Uris.Add(request.RequestUri);
        var bytes = request.Content is { } sent
            ? await sent.ReadAsByteArrayAsync(cancellationToken)
            : [];
        var body = StrictUtf8.GetString(bytes);
        Bodies.Add(body);

        if (!Answers.TryDequeue(out var json))
        {
            throw new InvalidOperationException("The script holds no answer for this request.");
        }

        var content = new StringContent(json, StrictUtf8, "application/json");

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }
}
