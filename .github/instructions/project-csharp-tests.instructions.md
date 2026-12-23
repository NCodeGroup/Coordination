---
description: This project's own C# test conventions, which add to the template's
applyTo: "**/*.Tests/**/*.cs"
---

# Project C# Test Conventions

These conventions are this project's own, for its `<Name>.Tests` projects, and add to `.github/instructions/csharp-tests.instructions.md`, which comes from the project template. Template updates never touch this file, and where the two differ, this file wins. `AGENTS.md` lists it.

- A test that counts or lists what a shared server holds narrows the range it reads to keys only it writes, such as the keys under its own probe token or a key `EtcdTestScope.NewKey` returns, never a range that other tests write to. The servers an assembly fixture starts, such as `EtcdServers`, `RespServers` and `PgServers`, serve every test class of their project, and xUnit runs those classes in parallel; every etcd test class and every etcd conformance target writes under the same prefix, `EtcdTestScope.KeyPrefix`, so another test's key can fall in any range they share at any moment. A count of every key under `ncode-coordination/_probe/` fails with `Expected: 0` and `Actual: 1` while a conformance target probes the same cluster, so such a test gives what it writes a token it chose and counts only the range under that token, such as `_probe/<token>/`.
- A provider's per-service unit tests cover each argument guard and each failure branch of its services that the contract suites of the conformance kit, `NCode.Coordination.Testing`, don't reach, such as an answer that a server should never give. Where a real server never gives that answer, a scripted one does: `EtcdScriptedServers.Create` answers each request with the next JSON body the test gives it.
- A test class for code that waits on or watches a server covers, besides the path that succeeds, an answer with no revision, a stream the server ends twice in a row, a cancellation before the wait and one during it, and a wait with nothing to wait for, which sends one read and no watch. A scripted test of such code asserts the revision its watch starts from and the range the watch covers, read from the body of each request, which `EtcdQueuedHandler.Bodies` records, not only the paths of its requests. A plan lists these cases in its first test step for such code.
