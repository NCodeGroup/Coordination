---
description: This project's own C# test conventions, which add to the template's
applyTo: "**/*.Tests/**/*.cs"
---

# Project C# Test Conventions

These conventions are this project's own, for its `<Name>.Tests` projects, and add to `.github/instructions/csharp-tests.instructions.md`, which comes from the project template. Template updates never touch this file, and where the two differ, this file wins. `AGENTS.md` lists it.

- A test that counts or lists what a shared server holds narrows the range it reads to keys only it writes, such as the keys under its own probe token or a key `EtcdTestScope.NewKey` returns, never a range that other tests write to. The servers an assembly fixture starts, such as `EtcdServers`, `RespServers` and `PgServers`, serve every test class of their project, and xUnit runs those classes in parallel; every etcd test class and every etcd conformance target writes under the same prefix, `EtcdTestScope.KeyPrefix`, so another test's key can fall in any range they share at any moment. A count of every key under `ncode-coordination/_probe/` fails with `Expected: 0` and `Actual: 1` while a conformance target probes the same cluster, so `EtcdProbeTests.RunAsync_OnTheClusterWithoutAUser_PassesAndLeavesNoProbeKey` gives its probe a known token through a mocked `IEtcdTokens` and counts only that token's `_probe/<token>/` range.
- A provider's per-service unit tests cover each argument guard and each failure branch of its services that the contract suites of the conformance kit, `NCode.Coordination.Testing`, don't reach, such as an answer that a server should never give. Where a real server never gives that answer, a scripted one does: `EtcdScriptedServers.Create` answers each request with the next JSON body the test gives it.
