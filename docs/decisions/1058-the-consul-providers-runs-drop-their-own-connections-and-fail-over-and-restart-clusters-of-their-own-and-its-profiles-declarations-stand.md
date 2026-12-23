# 1058. The Consul provider's runs drop their own connections and fail over and restart clusters of their own, and its profiles' declarations stand

- **Status:** Proposed
- **Date:** 2026-12-23
- **Deciders:** NCode Group

## Context

[ADR-1006](1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md)
rule 3 asks for injected faults: a dropped connection, a paused client, a server restart and a failover.
[ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md)
rule 7 gives the record and notification suites a run that calls the target's `DropConnections` once half its steps are
done, and
[ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md)
rule 2 gives the record watch suite one; both leave restarts and failovers to each provider, which
[ADR-1055](1055-the-etcd-providers-runs-pause-and-restart-the-leader-of-clusters-of-their-own-and-its-profiles-declarations-stand.md)
does for the etcd provider.
[ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)
rule 7 has the `consul-cluster` profile declare `consistency.linearizable-across-failover` and `durability.durable`,
and the `consul-single-server` profile `consistency.linearizable-until-failover` and `durability.durable`; its rule 4
and its consequences leave the proof of its failure mapping against real servers with injected faults to
[#84](https://github.com/NCodeGroup/Coordination/issues/84).
[ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md)
rule 2 says that Consul restarts a session's time on a leader failover, and
[ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)
rule 2 reads again from the last index after a failed read, at the one address the provider calls.

The Consul tests run every suite against one server of Consul 2.0 and of 2.1 with ACLs, and against a cluster of three
servers of each, with the concurrent runs; their targets dropped no connection, so the record, notification and record
watch suites' dropped-connection runs skipped. The seam's own tests show its answers on a server whose two peers are
paused. Proving the rest meets these forces:

- **F1. Shared servers.** Every Consul test class shares the servers that the test run starts, and xUnit runs the
  classes in parallel, so a fault in a shared cluster reaches every running test.
- **F2. A durable cluster.** Consul answers a write once a quorum of its servers holds it, and a new leader holds every
  committed write, so one history can span a change of leader.
- **F3. When a fault begins.** The kit counts a fault as begun once its delegate returns its task, and the second half
  of a run's calls takes milliseconds, so without a gate the calls end before the leader stops answering (ADR-1055 F3).
- **F4. One address.** The provider calls one address, and a server that doesn't lead forwards each request to the
  leader, so a provider whose server is the leader stops answering with it, and one whose server starts again loses
  its host port (F6).
- **F5. Servers in memory.** The shared servers keep their data directories in memory, which a container's stop
  empties.
- **F6. Host ports.** Docker gives a container that starts again a new host port unless the binding fixes it, as
  ADR-1030 F3 says.
- **F7. Election timing.** Consul scales its Raft timeouts by `raft_multiplier`, 5 by default, while a server holds a
  request that finds no leader for 7 seconds (`rpc_hold_timeout`) and the kit waits 10 seconds for a delivery.
- **F8. Docker's address pools.** Each cluster has a Docker network of its own, and a test run holds one for each
  cluster that runs at once, beside the etcd tests' clusters, so too many at once use up Docker's default address
  pools, which then refuse a new network with "all predefined address pools have been fully subnetted".
- **F9. Servers that come back.** Consul's autopilot removes a server that stays down from the Raft configuration and
  adds it back as a non-voter when it returns, so a fault that takes the leader down before that server votes again
  leaves the others without a quorum.

What Consul documents (read 2026-12-23): an entry is committed once it is stored durably on a quorum of servers, a write
answers once its entry is committed and applied, and when a quorum is unavailable the cluster is unavailable, since no
new entry can be committed; a server that doesn't lead forwards requests to the leader; `raft_multiplier` is 5 by
default, and HashiCorp recommends 1 in production, so that the servers find a failed leader and elect another sooner;
and `rpc_hold_timeout`, 7 seconds by default, is how long a server retries a request during an election. Autopilot's
dead server cleanup, on by default, removes failed servers from the Raft peer set, a server that joins votes only once
it has stayed healthy for the server stabilization time, 10 seconds by default, and HashiCorp's documentation turns the
cleanup off in test scenarios.

What a test run found on 2026-12-23, against `hashicorp/consul` `2.1.1` and `2.0.4`, clusters of three servers, on
Docker Desktop for Windows with Docker Engine 29.8.2:

- A paused leader was replaced after 6.7 seconds at the default `raft_multiplier`, and after 0.1 to 3.0 seconds once
  the pause returned at 1, over 36 pauses.
- A stopped leader was replaced within 2.8 seconds; a server whose data directory was on its container's disk started
  again on its container's address and another host port, and its cluster agreed on a leader again 2.4 to 4.9 seconds
  after the stop, over 36 restarts.
- With the provider's new connections held until the leader was paused or stopped, and the provider calling a
  follower, 2 to 5 connections opened after the release in each run, the record runs' histories stayed linearizable and
  the notification and record watch runs delivered as declared: the twelve runs passed in each of thirteen repeats,
  each run within 7 seconds.
- The six dropped-connection runs on the shared servers passed in each of twenty repeats, within half a second.
- A session of 15 seconds and a grant of 15 seconds on the caller's clock were renewed after the leader's pause, and the
  session-bound grant acquired again with the same fencing token and owner.
- A server whose two peers were paused failed a read as `unavailable` with its outcome known, and a write as
  `unavailable` with its outcome unknown, within the default 10-second request timeout, and answered again once they
  resumed.
- A single server on its disk held every record it acknowledged across a restart.
- A provider probed just after its server started failed its session check with 500, `Missing node registration`, as
  `unavailable`, until the server registered its node.
- On `2.1.1` at autopilot's defaults, a leader stopped for 20 seconds was gone from the Raft configuration within 10
  seconds and came back a non-voter; with the new leader then stopped, the two servers left named no leader for the 33
  seconds the test watched. With the cleanup off, the stopped server stayed a voter, and it and the third server elected
  a leader within 4 seconds of the second stop.

## Decision

**The Consul targets drop their own provider's connections, so the dropped-connection runs run on both releases. The
record, notification and record watch suites run again on clusters of three servers that each collection of three test
classes owns, whose dropped-connection run also pauses or restarts the leader while the provider calls a follower.
Tests of the provider prove what the suites can't, and the profiles' declarations stand.**

1. **Dropped connections.** Each target's provider opens its connections through a handler of its own whose sockets
   the target tracks, and its drop shuts each one down and fails when none was open, as the etcd targets' drop does.
2. **Clusters of their own.** For each release, one collection fixture starts three servers in memory whose fault
   pauses the leader, and another starts three servers on their containers' disks whose fault stops the leader and
   starts it again (F1, F5). The classes `Consul<release>Failover<suite>ContractTests` and
   `Consul<release>Restart<suite>ContractTests` run the record, notification and record watch suites on them with the
   `consul-cluster` profile and no token, the three classes of a cluster in one xUnit collection, so they run one after
   another and a test run holds four such clusters rather than twelve (F8). Each server of a cluster of three turns
   autopilot's dead server cleanup off, so a server that a fault takes down stays a voter and a fault that follows
   another at once still leaves a quorum (F9).
3. **Production timing.** Every test server sets `raft_multiplier` to 1, as HashiCorp recommends in production, so an
   election ends well within a server's hold and the kit's limits (F7).
4. **The fault.** Such a target's drop holds the provider's new connections and drops its open ones before it returns
   its task, so each later call waits for the fault (F3). It then reads the leader that every server names, pauses or
   stops it, lets the connections open, waits until the other servers agree on another leader, resumes the old leader
   or starts it again, and waits until every server agrees on a leader.
5. **A follower's address.** A fault target's provider calls the server that followed the leader when the target was
   created, and each of its connections opens to that server's host port as it is then, so the provider keeps its
   server across a later change of leader and a restart of that server (F4, F6).
6. **Tests of the provider.** On clusters of three of their own, a session, a grant on the caller's clock and a
   session-bound grant, each of 15 seconds, are renewed or acquired again after the leader's pause, the session-bound
   grant keeping its fencing token and owner; and a provider whose address is a server with both peers paused fails a
   read as `unavailable` with its outcome known and a write with its outcome unknown, then answers again once they
   resume. A single server on its disk holds every record it acknowledged across a restart. Each provider these tests
   create is probed again while its probe fails as `unavailable`, as on a server that hasn't registered its node yet.
7. **Waits on conditions.** Every wait polls a condition within a limit, never a fixed delay: the servers' agreement on
   a leader, within 60 seconds, a call that fails as `unavailable`, within 60 seconds, and the kit's own limits.
8. **Declarations stand.** Every run passes on both releases, so `consul-cluster` keeps
   `consistency.linearizable-across-failover` and `durability.durable`: across a failover or a restart of its leader no
   acknowledged write is lost, no call reported unapplied applies, sessions and grants outlive the change within their
   time to live, and every subscription and watch resumes or resyncs; a server cut off from the others refuses
   consistent reads and writes. `consul-single-server` keeps `consistency.linearizable-until-failover` and
   `durability.durable`. A run that fails is a finding for the provider, not a reason to change a declaration.

## Options considered

- **Faults in the shared cluster.** Rejected: they reach every running test (F1).
- **A cluster for each test class, as the etcd tests have.** Rejected: twelve clusters at once beside the etcd tests'
  twelve bring a test run near Docker's default address pools (F8), where a collection of three classes needs four.
- **A provider that calls the leader.** Rejected: the leader's pause takes the provider's own server, which shows an
  outage of its address, not a failover (F4).
- **The default `raft_multiplier`.** Rejected: an election takes about 7 seconds, as long as a server holds a request
  and near the kit's 10-second limit (F7).
- **Host ports reserved before the start, as for RESP's restarts.** Rejected: reading a server's host port as each
  connection opens is enough, as ADR-1055 found for etcd.
- **A partition by disconnecting a server's network.** Rejected: the server's published port goes with the network,
  and pausing its two peers cuts it off from them the same way.
- **A fault of the kit's own.** Rejected: it adds to the kit's public surface what a target's drop can already do.
- **Autopilot's default dead server cleanup.** Rejected: a server down for some seconds comes back a non-voter for 10
  seconds or more, and a fault in that window leaves the cluster without a leader, which the provider can't change
  (F9).

## Consequences

- The six dropped-connection runs that skipped run on both releases' shared servers.
- The record, notification and record watch suites run on four more clusters of three, each started when its
  collection runs, and the provider's fault tests start two clusters of three and single servers of their own.
- A change of leader, by a crash or by a stop, is checked by the same checker as every other run, so a provider change
  that loses an acknowledged write across one fails a run.
- The failure mapping of ADR-1039 rule 4 is tested against real servers with injected faults.
- The clusters and the fault tests need a Docker daemon on the machine that runs the tests, as every Consul test does.
- A host whose servers keep the default `raft_multiplier` sees calls fail as `unavailable` for longer during a
  failover, as long as an election takes.
- You chose wrong if a fault run fails for a reason the provider can't see, such as an election that a loaded machine
  starts at a `raft_multiplier` of 1 without a fault, or if Docker's pause stops being invisible to the paused server.

## References

- [ADR-1006](1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md),
  [ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md),
  [ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md),
  [ADR-1039](1039-the-consul-provider-speaks-consuls-http-api-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  [ADR-1042](1042-consul-sessions-delete-what-they-hold-when-they-end-and-a-grants-fencing-token-is-its-keys-creation-index.md),
  [ADR-1043](1043-consul-notifications-keep-a-topics-recent-messages-in-its-key-and-watches-diff-blocking-reads.md)
  and
  [ADR-1055](1055-the-etcd-providers-runs-pause-and-restart-the-leader-of-clusters-of-their-own-and-its-profiles-declarations-stand.md)
- [Consul: Consensus protocol](https://developer.hashicorp.com/consul/docs/concept/consensus), read 2026-12-23: a
  committed entry, a write that answers once committed and applied, quorum, and forwarding to the leader
- [Consul: Server resource requirements](https://developer.hashicorp.com/consul/docs/reference/architecture/server),
  read 2026-12-23: `raft_multiplier`'s default of 5 and the recommended 1 in production
- [Consul: Agent configuration](https://developer.hashicorp.com/consul/docs/reference/agent/configuration-file/general),
  read 2026-12-23: `rpc_hold_timeout` and `raft_multiplier`
- [Consul: Autopilot](https://developer.hashicorp.com/consul/docs/manage/scale/autopilot), read 2026-12-23: dead server
  cleanup, on by default and off in test scenarios, and the server stabilization time of 10 seconds
- [Docker: docker container pause](https://docs.docker.com/reference/cli/docker/container/pause/), read 2026-12-22: a
  pause suspends every process of a container through the freezer cgroup, unseen by the process
- The public API metadata of Testcontainers 4.17.0 and xunit.v3 4.0.4: a container's pause, stop, start and mapped
  port, and a collection fixture
- A test run on 2026-12-23 against `hashicorp/consul` `2.1.1` and `2.0.4` on Docker Engine 29.8.2
- Issue [#84](https://github.com/NCodeGroup/Coordination/issues/84)
