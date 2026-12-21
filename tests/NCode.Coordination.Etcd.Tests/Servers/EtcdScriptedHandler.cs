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

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        Uris.Add(request.RequestUri);
        if (!Answers.TryDequeue(out var json))
        {
            var exhausted = new InvalidOperationException(
                "The script holds no answer for this request."
            );

            return Task.FromException<HttpResponseMessage>(exhausted);
        }

        var content = new StringContent(json, StrictUtf8, "application/json");
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };

        return Task.FromResult(response);
    }
}
