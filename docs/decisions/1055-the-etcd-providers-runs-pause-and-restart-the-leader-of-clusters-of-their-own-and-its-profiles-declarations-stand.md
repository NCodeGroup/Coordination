# 1055. The etcd provider's runs pause and restart the leader of clusters of their own, and its profiles' declarations stand

- **Status:** Proposed
- **Date:** 2026-12-22
- **Deciders:** NCode Group

## Context

[ADR-1006](1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md)
rule 3 asks for injected faults: a dropped connection, a paused client, a server restart and a failover.
[ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md)
rule 7 gives the record and notification suites a run that calls the target's `DropConnections` once half its steps are
done, and
[ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md)
rule 2 gives the record watch suite one; both leave restarts and failovers to each provider.
[ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md)
rule 8 has the `etcd-cluster` profile declare `consistency.linearizable-across-failover` and `durability.durable`, and
the `etcd-single-member` profile `consistency.linearizable-until-failover` and `durability.durable`; its consequences
leave the proof of its failure mapping against real servers with injected faults to
[#76](https://github.com/NCodeGroup/Coordination/issues/76).
[ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md)
rule 2 says that etcd may hold a lease longer than its time to live, as after a change of leader, and
[ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md)
rule 5 resumes a broken stream on the next endpoint from the revision after the last it delivered.

The etcd tests run every suite against one member of etcd 3.5 and of 3.7 with authentication, and the record and
transaction suites against a cluster of three members of each, with the concurrent runs and the dropped-connection runs;
the seam's own tests show its answers on a member whose two followers are paused. Proving the rest meets these forces:

- **F1. Shared servers.** Every etcd test class shares the servers that the test run starts, and xUnit runs the classes
  in parallel, so a fault in a shared cluster reaches every running test.
- **F2. A durable cluster.** etcd answers a write once a quorum holds it, and a new leader holds every committed write,
  so one history can span a change of leader, as a volatile server's history can't span its restart (ADR-1030 F2).
- **F3. When a fault begins.** The kit counts a fault as begun once its delegate returns its task. The second half of a
  run's calls takes milliseconds and a container's pause or stop tens of them, so without a gate the calls end before
  the leader stops answering: in a test run, no request of a record run reached a member after the pause.
- **F4. Members in memory.** The shared members keep their data directories in memory, which a container's stop
  empties.
- **F5. Host ports.** Docker gives a container that starts again a new host port unless the binding fixes it, as
  ADR-1030 F3 says.
- **F6. A member that gives up.** A member whose leader is paused waits 7 seconds before it fails a write (ADR-1047's
  test run), while an election takes about a second.

What etcd documents (the Failure modes page, read 2026-12-22): a failed leader is replaced after about an election
timeout; writes sent during the election wait for the new leader; writes the old leader hadn't committed may be lost
and their requests may time out, and no committed write is ever lost; the new leader extends every lease's timeout, so
no lease expires before its granted time to live; and in a partition the minority side is unavailable, a leader there
stepping down.

What a test run found on 2026-12-22, against `quay.io/coreos/etcd` `v3.7.4` and `v3.5.36`, clusters of three members,
on Docker Engine 29.10.2 on Linux:

- A paused leader was replaced in 1.0 to 1.9 seconds, and a stopped one at once, its stop handing over the
  leadership.
- A member whose data directory was on its container's disk started again in 0.3 to 1.2 seconds, on another host port,
  and its cluster agreed on a leader again; one member restarted that way held every record it had acknowledged.
- With the provider's new connections held until the leader was paused or stopped, the record runs' histories stayed
  linearizable and the notification and record watch runs delivered as declared: the twelve runs passed in each of six
  repeats, each run within 4 seconds.
- A session and its grants of 15 seconds were renewed after the leader's pause, with the same fencing token.
- A member whose two peers were paused failed a read as `unavailable` with its outcome known, and a write as
  `unavailable` with its outcome unknown, within the default 10-second request timeout.

## Decision

**The etcd provider's tests run the record, notification and record watch suites again on clusters of three members
that each test class owns, whose dropped-connection run also pauses or restarts the leader, so the kit's checker and
delivery checks hold across a change of leader. Tests of the provider prove what the suites can't, and the profiles'
declarations stand.**

1. **Clusters of their own.** For each release, one class fixture starts three members in memory whose fault pauses the
   leader, and another starts three members on their containers' disks whose fault stops the leader and starts it
   again (F1, F4). The classes `Etcd<release>Failover<suite>ContractTests` and
   `Etcd<release>Restart<suite>ContractTests` run the record, notification and record watch suites on them with the
   `etcd-cluster` profile and no user. A restart class's target gives the kit a session timing of 6 seconds that ends
   within 10, so a test that lets a session end has 3 seconds, where the kit's own timing gives 1, to write and read
   what the session holds, since each commit of those members waits on a disk that other test runs may load.
2. **The fault.** Such a target's drop holds the provider's new connections and drops its open ones before it returns
   its task, so each later call waits for the fault (F3). It then reads every member's status to find the leader,
   pauses or stops it, lets the connections open, waits until the other members agree on another leader, resumes the old
   leader or starts it again, and waits until every member agrees on a leader. Its requests wait 3 seconds, longer than
   an election and shorter than a member's 7 (F6).
3. **Endpoints as they are.** A test cluster reads its members' endpoints from their containers when asked, so a test
   after a restart reaches the restarted member at its new host port (F5). A run's provider keeps the old endpoint,
   whose refused connections fail as `unavailable` with their outcome known.
4. **Tests of the provider.** On a cluster of three of its own, a session and its grants, of 15 seconds, are renewed
   after the leader's pause, the session-bound grant keeping its fencing token and owner; and a provider whose one
   endpoint is a member with both peers paused fails a read as `unavailable` with its outcome known and a write with its
   outcome unknown, then answers again once they resume. A single member on its disk holds every record it acknowledged
   across a restart.
5. **Waits on conditions.** Every wait polls a condition within a limit, never a fixed delay: the members' agreement on
   a leader, within 60 seconds, a call that fails as `unavailable`, within 60 seconds, and the kit's own limits. Each
   limit leaves room for a machine that other test runs load, since a restart that runs out of it can leave a class's
   later tests a member short, and a wait that passes ends as soon as its condition holds.
6. **Declarations stand.** Every run passes on both releases, so `etcd-cluster` keeps
   `consistency.linearizable-across-failover` and `durability.durable`: across a failover or a restart of its leader no
   acknowledged write is lost, no call reported unapplied applies, sessions and grants outlive the change within their
   time to live, and every subscription and watch resumes or resyncs. `etcd-single-member` keeps
   `consistency.linearizable-until-failover` and `durability.durable`. A run that fails is a finding for the provider,
   not a reason to change a declaration.

## Options considered

- **Faults in the shared cluster.** Rejected: they reach every running test (F1).
- **Tests of the provider alone, as for RESP's restarts.** Rejected: etcd's durability lets the kit's checker search one
  history across the change of leader (F2), which a test of its own would repeat less thoroughly.
- **A fault of the kit's own.** Rejected: it adds to the kit's public surface what a target's drop can already do.
- **A drop that only pauses the leader.** Rejected: the run's calls end before the pause (F3).
- **Host ports reserved before the start, as for RESP's restarts.** Rejected: reading the endpoints after a start is
  enough, without the retries and replaced containers that reserved ports need on Docker Desktop.
- **A partition by disconnecting a member's network.** Rejected: the member's published port goes with the network,
  and pausing its two peers cuts it off from them the same way.
- **The default request timeout.** Rejected: a call to a member whose leader is paused would wait 7 seconds (F6), near
  the kit's 10-second limit for an answer.

## Consequences

- The record, notification and record watch suites run on twelve more clusters of three, each started when its class
  runs, and the fault and restart tests start six clusters of their own.
- A change of leader, by a crash or by a stop, is checked by the same checker as every other run, so a provider change
  that loses an acknowledged write across one fails a run.
- The provider's failure mapping is tested against real servers with injected faults, as ADR-1047 expects.
- The clusters and the fault tests need a Docker daemon on the machine that runs the tests, as every etcd test does.
- Each cluster has a Docker network of its own, and a test run holds one for each cluster that runs at once, so
  another test run or other networks beside it can use up Docker's default address pools, which then refuse a new
  network with "all predefined address pools have been fully subnetted".
- You chose wrong if a fault run fails for a reason the provider can't see, such as an election that a pause of under a
  second doesn't start, or if Docker's pause stops being invisible to the paused member.

## References

- [ADR-1006](1006-every-provider-passes-one-conformance-kit-that-checks-recorded-histories-against-each-guarantee.md),
  [ADR-1019](1019-concurrent-runs-record-histories-and-a-checker-searches-each-keys-history-for-a-linearization.md),
  [ADR-1030](1030-the-resp-providers-runs-drop-its-own-connections-restart-and-fail-over-servers-of-their-own-and-repeat-every-suite-on-clusters.md),
  [ADR-1047](1047-the-etcd-provider-speaks-etcds-json-gateway-through-requests-of-its-own-and-can-share-the-hosts-httpclient.md),
  [ADR-1050](1050-etcd-sessions-are-leases-that-end-what-they-bind-and-a-grants-fencing-token-is-its-keys-creation-revision.md)
  and
  [ADR-1051](1051-etcd-notifications-are-numbered-by-their-topic-keys-version-and-watches-resume-from-the-last-revision-delivered.md)
- [etcd: Failure modes](https://etcd.io/docs/v3.7/op-guide/failures/), read 2026-12-22: leader failure, the election
  timeout, committed and uncommitted writes, lease timeouts after an election, and partitions
- [Docker: docker container pause](https://docs.docker.com/reference/cli/docker/container/pause/), read 2026-12-22: a
  pause suspends every process of a container through the freezer cgroup, unseen by the process
- The public API metadata of Testcontainers 4.17.0: a container's pause, stop, start and mapped port
- A test run on 2026-12-22 against `quay.io/coreos/etcd` `v3.7.4` and `v3.5.36` on Docker Engine 29.10.2 on Linux
- Issue [#76](https://github.com/NCodeGroup/Coordination/issues/76)
