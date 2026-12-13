# Verification of reviews/proxy.md (X-1 to X-7), branch review/round-2

Read only: nothing was built or run; every verdict comes from reading code, tests and docs.

| id | verdict | severity | evidence |
|---|---|---|---|
| X-1 | CONFIRMED | low (was medium) | `UpdateProxySettings.Run` saves any normalized http/https address with `SaveAsync(url, null, enabled)` and no `StepUp` (src/Pages/Service/Settings/UpdateProxySettings.cs:14, :29), and `SendAsync` puts the saved key on `cfg.Url` (src/Pages/Integrations/Proxy/HttpProxyClient.cs:92-93); `ProxyUrl.Normalize` checks only the form (src/Pages/Logic/Proxy/ProxySettings.cs:60-67). docs/DECISIONS.md:7 (2026-12-05) decides "keeps the saved key", but does not weigh the address as the key's destination, so it is not an accepted risk. Low: the caller needs `settings.write`, and since docs/DECISIONS.md:19 the step-up from the form is one button press. |
| X-2 | CONFIRMED | low | `SetAnswerAsync`/`SetRefusedAsync` filter only on `id` and `route_want = 'present'` (src/Pages/Logic/Proxy/RouteStore.cs:56-61); a rename sets `route_since = null`, `asked` (src/Pages/Logic/Sites/SiteStore.cs:76-80); the late answer for the old host (src/Pages/Logic/Proxy/RouteEngine.cs:99, :160, list read at :114 before the call at :132) fills `route_since`, so RouteStore.cs:44 never sends the PUT and RouteEngine.cs:159 sets `removed_by_owner`. No test covers a rename during a call. |
| X-3 | CONFIRMED | low | The unpublish SQL sets `route_want = 'none'`, `route_state = 'none'` when `route_want = 'present' and route_since is null` (src/Pages/Logic/Sites/SiteStore.cs:113-114), no `route_removals` row; `route_since` is only filled by an answer that arrived (RouteEngine.cs:99), so a PUT the proxy applied but whose answer was lost leaves a route nobody deletes. The test store copies the same rule (tests/Pages.Tests/RouteEngineTests.cs:22), so no test proves otherwise. docs/ARCHITECTURE.md:212 describes "null = not asked yet", which is the wrong reading, not a decision. |
| X-4 | CONFIRMED | low | After 429 on DELETE the step returns zero (RouteEngine.cs:85-89); the next step skips deletes (:58) and `PollAsync` returns `Idle` or `due` without `_deleteBlockedUntil` (:115, :125-127). A taken-back site with a held delete is not `Pending` (RouteEngine.cs:14: only `removing` counts), so the wait is up to 10 min. Narrower than written: when another site is pending the poll cadence (5 s / 30 s / 2 min) wakes the job sooner. The test at RouteEngineTests.cs:255-268 only passes because a 3 minute run covers it with an ask in play. |
| X-5 | CONFIRMED | low | docs/ARCHITECTURE.md:210 names `src/Pages/Proxy/` (no such folder); :213 names `/api/pages-proxy` and :216 `GET /api/sites/{id}/route`, `.../ask`, `.../check`: no such string in src/Pages; the part is `/sites/{id:guid}/route` (src/Pages/Pages/Sites/SiteRoutePart.cs:9) and the settings post to `/settings` (src/Pages/Pages/Settings/SettingsPage.cs:12). Not checked: whether the base maps services under generated `/api` paths. |
| X-6 | CONFIRMED | nit (was low) | `IProxyClient.GetAsync(host)` (src/Pages/Integrations/Proxy/ProxyModels.cs:30, HttpProxyClient.cs:31-38) has no caller in src; only tests/Pages.Tests/ProxyClientTests.cs:21-27 call it. The plan had a use (docs/ARCHITECTURE.md:109, "one host, after a change, for the page of that site") that was not built. |
| X-7 | CONFIRMED | low, latent | A body over 64 KB reads as null (HttpProxyClient.cs:129), `ListAsync` returns `Bad` = `Unreachable` (:49, :81), and `Trouble` sets `_blockedUntil` for every kind of call (RouteEngine.cs:133, :180-181); tests/Pages.Tests/ProxyClientTests.cs:68-72 fixes this outcome. Only reachable when the key's own routes pass roughly 300 (the list holds only this app's routes, docs/ARCHITECTURE.md:108); with a grant maximum like the "2 of 5" of the docs it cannot happen. |

Verdicts: 7 CONFIRMED, 0 REFUTED, 0 ACCEPTED-BY-DECISION. Severity lowered for X-1 and X-6.

## Fixes

**X-1** (needs the owner's choice between the two variants, because it changes the decision of 2026-12-05; recommended: drop the key)
- src/Pages/Service/Settings/UpdateProxySettings.cs: compare scheme, host and port of `current.Url` and the new `url`. When they differ and `current.Key` is not null: delete the key, force `enabled = false`, audit `key=dropped`. A change of only the path keeps the key.
- src/Pages/Logic/Proxy/ProxySettings.cs: `SaveAsync` gets a way to clear the key (`DeleteInstanceAsync(KeyKey)`).
- src/Pages/Pages/Settings/SettingsPage.cs and the de/en texts: a line "a new address needs the key again".
- docs/DECISIONS.md: one sentence that replaces "keeps the saved key" for a changed address.
- Test (tests/Pages.Tests/RouteWiringTests.cs, beside the test at :147): save address A and a key, post address B without a key; assert `keySet` is false, the switch is off, and the fake proxy at B saw no `Authorization` header on "Test" and on an engine step; a change of only the path keeps the key.

**X-2**
- src/Pages/Logic/Proxy/RouteEngine.cs: `IRouteStore.SetAnswerAsync` and `SetRefusedAsync` take the site's name the call was made for (`work.Host` is known in `ChangeAsync`; `site.Name` in `ApplyAsync`); carry the name in `RouteWork`.
- src/Pages/Logic/Proxy/RouteStore.cs:56-61: add `and name = $n` to both updates.
- tests/Pages.Tests/RouteEngineTests.cs: the in-memory store applies the same guard. New test: publish `a`, let the fake proxy rename the site to `b` inside the PUT (a hook in the handler), run on; assert one `PUT b.example.com` was sent and the state of `b` is `asked` or `active`, never `refused / removed_by_owner`. A second test does the rename inside `GET /routes`.

**X-3**
- src/Pages/Logic/Sites/SiteStore.cs:113-114: on unpublish keep `'none'` only for `route_state = 'none'`; for `route_want = 'present'` always set `'absent'` (also with `route_since is null`), and drop the second branch of the `route_state` case, so the job sends a DELETE (a 404 finishes it at once, HttpProxyClient.cs:60).
- tests/Pages.Tests/RouteEngineTests.cs:22: the test store's `Unpublish` follows the same rule. New test: publish, the fake proxy applies the PUT but answers 500 (or times out), unpublish, run; assert one DELETE was sent and the fake proxy holds no route. In tests/Pages.Tests/RouteWiringTests.cs:42 add the same over the real SQL.
- docs/ARCHITECTURE.md:212: "null = no answer yet".

**X-4**
- src/Pages/Logic/Proxy/RouteEngine.cs: in `StepAsync`, when `_deleteBlockedUntil > now` and a delete is held (a second store question, or `NextChangeAsync(now, true)` returning a delete), return `min(wait of the poll, _deleteBlockedUntil - now)`; for queued removals use the earliest `route_removals.retry_after` the same way (a small `IRouteStore` method, RouteStore.cs).
- tests/Pages.Tests/RouteEngineTests.cs: new test with only a removal queued and no site tracked, `DeleteLimit = 60`: after 61 s of fake time the second DELETE was sent (today it comes after 10 min). Assert the step's returned wait is at most 60 s.

**X-5**
- docs/ARCHITECTURE.md:210, :213, :216: name the real folders (`Integrations/Proxy`, `Logic/Proxy`, `Data/Proxy`, `Workers`, `Service/Settings`), the services (`ReadProxySettings`, `UpdateProxySettings`, `ChangeProxyKey`, `TestProxy`; route state, ask, check) and the pages (`/settings`, the part `/sites/{id}/route`). A doc-only change; proof is a grep that every path named there exists.

**X-6**
- Remove `GetAsync(host)` from src/Pages/Integrations/Proxy/ProxyModels.cs:29-30 and HttpProxyClient.cs:31-38, and the three asserts in tests/Pages.Tests/ProxyClientTests.cs:21-27; mark docs/ARCHITECTURE.md:109 as not used. Proof: the build and the remaining client tests. (Or build "Check now" of one site on it; that is new behaviour.)

**X-7**
- src/Pages/Integrations/Proxy/HttpProxyClient.cs: `ReadAsync` takes a cap; `ListAsync` uses a larger one (for example 1 MB), the other calls keep 64 KB. An oversized or unreadable list gets its own outcome (not `Unreachable`), and src/Pages/Logic/Proxy/RouteEngine.cs:133 then only delays the next poll, without `_blockedUntil`, so asks and deletes go on.
- Tests: tests/Pages.Tests/ProxyClientTests.cs:68 becomes "a list of 100 KB is read; one over the list cap is told apart from unreachable"; tests/Pages.Tests/RouteEngineTests.cs: with an oversized list a queued PUT is still sent and the status is not "unreachable".
