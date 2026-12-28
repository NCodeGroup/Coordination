// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.DependencyInjection;

namespace NCode.Coordination.Site.Tests;

// The samples of the site's membership guide and example, so it mirrors no single type.
public sealed class MembershipSamples
{
    private const int WatchTimeoutMilliseconds = 60_000;

    #region JoinAsync Tests

    [Fact]
    public async Task JoinAsync_WhenTheGroupIsEmpty_ListsTheNode()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sessions = services.GetRequiredService<ISessionService>();
        var memberships = services.GetRequiredService<IMembershipService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: MembershipGuide
        var keyspace = new Keyspace("shop");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var session = await sessions.OpenAsync(keyspace, timeToLive, null, cancellationToken);

        // The node joins the group with its session, so its entry ends with the session.
        var group = keyspace.CreateKey("workers");
        var member = new Member(session.Id, "node-a", "http://10.0.0.4:8080");
        var status = await memberships.JoinAsync(group, member, null, cancellationToken);

        var view = await memberships.ReadAsync(group, null, cancellationToken);
        foreach (var listed in view.Members)
            Console.WriteLine($"{listed.NodeId} at {listed.Address}");
        // end-snippet

        Assert.Equal(MembershipJoinStatus.Joined, status);
        var only = Assert.Single(view.Members);
        Assert.Equal(member.NodeId, only.NodeId);
    }

    #endregion

    #region WatchAsync Tests

    [Fact(Timeout = WatchTimeoutMilliseconds)]
    public async Task WatchAsync_WhenANodesSessionCloses_YieldsAViewWithoutTheNode()
    {
        await using var services = SampleHost.Create(TimeProvider.System);
        var sessions = services.GetRequiredService<ISessionService>();
        var memberships = services.GetRequiredService<IMembershipService>();
        var cancellationToken = TestContext.Current.CancellationToken;

        // begin-snippet: MembershipExample
        var keyspace = new Keyspace("shop");
        var duration = TimeSpan.FromSeconds(30);
        var timeToLive = new TimeToLive(duration);
        var session = await sessions.OpenAsync(keyspace, timeToLive, null, cancellationToken);
        var group = keyspace.CreateKey("workers");
        var member = new Member(session.Id, "node-a", "http://10.0.0.4:8080");
        await memberships.JoinAsync(group, member, null, cancellationToken);

        // Each view is the whole group: share the work among its members again.
        var seen = new List<int>();
        await foreach (var view in memberships.WatchAsync(group, null, cancellationToken))
        {
            seen.Add(view.Members.Length);
            if (view.Members.IsEmpty)
                break;

            // Stands in for node-a stopping: its entry leaves with its session.
            await sessions.CloseAsync(session.Id, null, cancellationToken);
        }
        // end-snippet

        Assert.Equal([1, 0], seen);
    }

    #endregion
}
