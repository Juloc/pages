# Serving review, verified (round 2)

Read only: code, tests and docs were read; nothing was built or run.

| id | verdict | severity | evidence |
|---|---|---|---|
| S-1 | CONFIRMED | medium | The 421 middleware refuses every host that is the preview host or `<existing site>.<domain>` (`src/Pages/PagesHost.cs:93-101`, `src/Pages/Serving/SiteDirectory.cs:75-80`); `CheckNameAsync` refuses only the fixed list, the setting and the preview label (`src/Pages/Logic/Sites/PagesSettingsStore.cs:30-39`), `Validate` never looks at the request's host (`src/Pages/Service/Settings/UpdatePagesSettings.cs:18-27`), and no code adds "the app's own label" that `SiteNames.cs:11-12` promises. One correction: the app still answers on the loopback port with `Host: localhost`, so a database change is not the only way back, but the normal way in is shut. |
| S-2 | CONFIRMED | low (was medium) | `IsSiteOrPreviewHostAsync` runs `select exists` on `sitesDb.Data` with no memory for every app request whose host is under the domain (`src/Pages/Serving/SiteDirectory.cs:79`). Lower severity: the sites port holds a connection only for its short lookups, not while a body is sent (`SiteServer.cs:118-146`), so a wait is short and a 500 needs a slow database; the extra query per request and the tie to the small pool are real. |
| S-3 | ACCEPTED-BY-DECISION | low | The slot is held for the whole body (`src/Pages/Serving/SiteServer.cs:61-75`) and no `MinResponseDataRate` is set (`PagesHost.cs:55-59`), but the docs state the choice: "limits only concurrent requests (64, then 503); a per-address limit is the proxy's job" (`docs/STATE.md:37`, `src/Pages/Serving/HostNames.cs:24-28`). Hardening is optional, no fix required. |
| S-4 | CONFIRMED | low | `ConfigAsync` calls the base `SettingsStore.GetInstanceAsync`, which is an uncached query on the base's data source (`base/src/Base.Web/Settings/SettingsStore.cs:28-29`), and every caller that sees the expired entry asks again (`src/Pages/Serving/SiteDirectory.cs:43-52`). |
| S-5 | CONFIRMED (known, open) | low | `File.Move(..., overwrite: true)` is the last step inside the transaction, the commit comes after it (`src/Pages/Logic/Sites/SiteFileStore.cs:87-94`); `SiteRepair.Make` skips every file whose path is booked (`src/Pages/Logic/Sites/SiteRepair.cs:47`), and the ETag is the booked hash (`SiteServer.cs:145`). `docs/STATE.md:11` lists it as open ("an overwrite whose commit fails has already replaced the old file"), not as accepted. |
| S-6 | CONFIRMED | low | `NameOf` checks length and "no dot" only (`src/Pages/Serving/SiteDirectory.cs:86-91`), and at 1000 entries the whole memory is cleared (`:68`). Note: random labels that pass the name rule flush the memory just as well, so the character rule alone does not close it. |
| S-7 | ACCEPTED-BY-DECISION | low | `frame-ancestors 'none'` on every site answer is the written design (`docs/ARCHITECTURE.md:66`) and is pinned by tests (`tests/Pages.Tests/SiteServerTests.cs:228-242`, `tests/Pages.Tests/PipelineTests.cs:225-233`). Only `frame-src 'self'` is misleading (it allows nothing that loads); changing it to `'none'` is cosmetic. |
| S-8 | CONFIRMED | low | `IsSitesRequest` is called only by a test (`tests/Pages.Tests/SiteServerTests.cs:280-283`; wiring uses `BranchOf`, `PagesHost.cs:90-91`); `docs/STATE.md:44` still names it; `SiteStore.ListSql` and `SiteStore.ListAsync` have no caller in `src` or `tests` (`src/Pages/Logic/Sites/SiteStore.cs:16,21-22`); `FindAsync` repeats `FindSql` (`:24-25`). |

## Fixes for the confirmed ones

**S-1**
- `src/Pages/Logic/Sites/PagesSettingsStore.cs`: `CheckNameAsync(raw, appHost, ct)`: when the domain is set and `HostNames.Normalize(appHost)` equals `<name>.<domain>`, return `name_refused`. Pass the request's host from `src/Pages/Service/Sites/CreateSite.cs` and `UpdateSite.cs` (from the call's client data; if the base's `Call` does not carry the host, that is a missing base part: tell the base chief, C-14).
- `src/Pages/Service/Settings/UpdatePagesSettings.cs`: in `Run` (it needs a read) refuse with a field error when the preview host equals the request's host (`previewHost`), and when the new domain makes `<existing site name>.<domain>` equal to the request's host (`domain`).
- Belt and braces in `src/Pages/PagesHost.cs:93-101` is not advised (a host check that lets "the current host" through would defeat the 421).
- Correct the comment in `src/Pages/Logic/Sites/SiteNames.cs:11-12` and `docs/ARCHITECTURE.md:46` in the same commit.
- Tests: `tests/Pages.Tests/PipelineTests.cs`: with domain `example.com` and requests on `sites.example.com`, creating and renaming a site to `sites` gives `name_refused`; saving `previewHost = sites.example.com` gives a field error; afterwards `/api/health` with that host still answers 200.

**S-2**
- `src/Pages/Serving/SiteDirectory.cs`: give `SiteDirectory` the app's own `NpgsqlDataSource` for `IsSiteOrPreviewHostAsync` and remember the answer per host for `Ttl` in a second dictionary with the same version check and the same cap; `Invalidate` clears it (it is already called on create, rename, delete and settings; check that `SiteStore.CreateAsync` and the rename call it, else a new site's host would answer on the app port for up to 5 seconds).
- Wiring in `src/Pages/PagesHost.cs:81`.
- Test: `tests/Pages.Tests/SiteServerTests.cs` or `PipelineTests.cs`: two app requests with a site's host inside the TTL cause one query (count through a fake clock and a counting data source, or assert on the directory's memory); after `Invalidate` a fresh site's host is refused with 421 at once.

**S-4**
- `src/Pages/Serving/SiteDirectory.cs:43-52`: read the two keys with `sitesDb.Data` (`select key, value::text from instance_settings where key = any($1)`) and refresh with single flight: keep one `Task<Config>` in a field (set with `Interlocked.CompareExchange`), callers that see an expired entry while a refresh runs get the old value (or await the one task when there is none).
- Test: `tests/Pages.Tests/SiteServerTests.cs`: 50 parallel `FindPublishedAsync` calls after the TTL ran out (fake clock) lead to one settings read.

**S-5**
- `src/Pages/Logic/Sites/SiteFileStore.cs:87-94`: catch a failure of `InTransactionAsync` after the move happened (a flag set right after `File.Move`); then, in a new transaction with a fresh token, write the row from the file on disk (the size and hash are already known: `size` and the hash computed before the transaction, so keep the hash bytes in a local instead of `GetHashAndReset()` inside the lambda) and run `Totals`; rethrow only if that fails too.
- Second line of defence in `src/Pages/Logic/Sites/SiteRepair.cs`: load `bytes` with the index and, for a booked file whose length differs, rehash and update the row (same-size changes stay unseen; that is the cheap variant).
- Tests: `tests/Pages.Tests/SiteRepairTests.cs`: a booked file with another length gets its row rebooked (size and SHA-256) by `Make`/`RunAsync`. For the store: a test with a data source whose commit fails once is hard without a seam; the repair test is the proof, the store path is checked by reading.
- Move the line in `docs/STATE.md:11` from "open" to done in the same commit.

**S-6**
- `src/Pages/Serving/SiteDirectory.cs:86-91`: `NameOf` returns null unless the label passes the character rule (extract the pure check from `SiteNames.Check` into `SiteNames.IsWellFormed(label)` and use it in both places).
- `src/Pages/Serving/SiteDirectory.cs:68`: when the memory is full, drop the misses (entries with `Site == null`) and expired entries instead of everything; store no new miss while it is still full. Hits are bounded by the number of published sites, so real sites keep their entry during a flood of well-formed random names.
- Tests: `tests/Pages.Tests/SiteServerTests.cs`: `NameOf("a_b.example.com", "example.com")` and `"-a.example.com"` are null; after `MaxCached` + 1 unknown hosts the entry of a published site is still answered without a query (counting stand-in for the lookup).

**S-8**
- Remove `SiteServer.IsSitesRequest` (`src/Pages/Serving/SiteServer.cs:23`) and move the test at `tests/Pages.Tests/SiteServerTests.cs:276-284` to `BranchOf`; remove `SiteStore.ListSql` and `SiteStore.ListAsync`; let `FindAsync` use `FindSql`; correct `docs/STATE.md:44` to the `BranchOf` wiring.
- Proof: the build is green with the members gone; the changed test passes.

## Optional (no finding to fix)
- S-3: a stricter `MinResponseDataRate` on the sites listener, or one sentence in `docs/ARCHITECTURE.md` that the proxy must limit per address and time.
- S-7: `frame-src 'none'` so the policy says what happens (needs the two tests changed), or the owner decides for `frame-ancestors 'self'` + `SAMEORIGIN`.
