// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;

namespace NCode.Coordination.Consul.Tests.Servers;

/// <summary>
/// Answers each request with the next answer of a script, and records each request, so a test decides what Consul
/// answers and reads what the provider sent.
/// </summary>
/// <param name="answers">The answers, in the order of the requests.</param>
internal sealed class ConsulScriptedHandler(params IEnumerable<ConsulScriptedAnswer> answers)
    : HttpMessageHandler
{
    // The header's name is written out, as Consul sends it, not read from the provider, so a wrong name there fails the
    // tests that read an index.
    private const string IndexHeader = "X-Consul-Index";

    private Queue<ConsulScriptedAnswer> Answers { get; } = new(answers);

    private List<ConsulScriptedRequest> Received { get; } = [];

    private Lock Gate { get; } = new();

    private TaskCompletionSource HeldSource { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Gets a task that completes when the handler holds a request that the script leaves unanswered.
    /// </summary>
    public Task Holding => HeldSource.Task;

    /// <summary>
    /// Gets a copy of each request the handler received, in the order it received them.
    /// </summary>
    public IReadOnlyList<ConsulScriptedRequest> Requests
    {
        get
        {
            using var scope = Gate.EnterScope();
            return [.. Received];
        }
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var target = request.RequestUri?.PathAndQuery ?? string.Empty;
        var body = "";
        if (request.Content is { } content)
        {
            body = await content.ReadAsStringAsync(cancellationToken);
        }

        var seen = new ConsulScriptedRequest(request.Method, target, body);
        ConsulScriptedAnswer? answer;

        // A block, not a using declaration: the answer is built outside the lock.
        using (Gate.EnterScope())
        {
            Received.Add(seen);
            Answers.TryDequeue(out answer);
        }

        if (answer is null)
        {
            throw new InvalidOperationException($"The script holds no answer for {target}.");
        }

        if (answer.Held)
        {
            HeldSource.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        var answered = new StringContent(answer.Body, Encoding.UTF8, "application/json");
        var response = new HttpResponseMessage(answer.Status) { Content = answered };
        if (answer.Index is { } index)
        {
            var text = index.ToString(CultureInfo.InvariantCulture);
            response.Headers.Add(IndexHeader, text);
        }

        return response;
    }
}
