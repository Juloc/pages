# State: where pages stands

**2026-12-01, 0.2.0 released and deployed** (GitHub Release v0.2.0; on the server the app joins the network `proxy` and resolves the proxy app's alias). The old mini-site has the start-page switch on (unknown addresses show its page; `/privacy` and `/terms` still redirect to their folders). Waiting for the owner to create pages' grant in the proxy app and paste the key; then publishing is tested against the real proxy with a test site.

**2026-12-05, slice P0 of the move to base 1.4.0 is built on branch `move-1.0`** (not merged, not released; details in [MOVE-1.0.md](MOVE-1.0.md)): `PagesHost.cs` replaces `Program.cs` (the four calls, the definition, the sites port branched before `UseBase`), `HubFraming` is gone, the 0.x JSON endpoints are cut out, the app builds, starts and answers the base's own pages; 200 tests pass, 11 pipeline tests are skipped until P1. The app has no page of its own yet (`/` is 404) until P2.

**2026-12-05, slice P3 of the move is built on branch `move-p3`** (clean: 0.x files, minimal Compose, Dockerfile with health check, CI as the base template, Dependabot; details, the stack update and what is left in [MOVE-1.0.md](MOVE-1.0.md), "P3 done").

**2026-12-05, slice P1 of the move is built on branch `move-1.0`** (base dev 2.0.0-dev.1, synced to `e2a9de5`; not merged, not released): every endpoint of the old API is a service in `Service/Sites` and `Service/Settings`, the layers and topic folders are in place, the clock comes from `TimeProvider`, the 11 skipped tests run again against the services (details and what is left in [MOVE-1.0.md](MOVE-1.0.md), "P1 done"). Still no page of its own (P2).

**2026-12-01, the move to base 1.0 is planned** ([MOVE-1.0.md](MOVE-1.0.md)): slices P0 to P4, built after `finance` has moved and with the owner's go. A trial run of the migration script on a copy worked.

**2026-11-29, the family's order (from the base chief, owner's plan):** caddy first, then pages. **pages waits until caddy 1.0**, then: push 0.2.0 (3 local commits, not pushed), test "Publish" against the real caddy, fix the 404 on unknown paths and the preview host, README and releases by DOC-01 to DOC-05 (base rules), base 0.4.12 (minimal Compose, the database without a port, `docs/LESSONS.md`, kebab-case names), commits as `Juloc <25334456+Juloc@users.noreply.github.com>` (the 3 local commits must be re-authored before the push), actions pinned by hash, Dependabot monthly, docs in English. Push and release only with the owner's yes.


**2026-11-27, milestone 3 built (version 0.2.0, not released, not pushed):** the client of the proxy app ([ARCHITECTURE.md](ARCHITECTURE.md), "As built (milestone 3)"). Publishing asks for the route when the settings card "Proxy-App" is filled and on; take back, rename and delete remove it; the site page shows state, reason, certificate date, "Jetzt prüfen" and "Erneut anfragen". 209 tests pass (45 new: client over a stand-in, the engine with a fake clock, the pacing, wiring through the whole app with a real database, the key never in an answer, the texts in both languages). **Looked at** (stand-in proxy in a container, throwaway account): settings card and test at 375 px light; site page asked at 375 px; active with certificate date and refused with reason and "Erneut anfragen" wide dark. **Not checked:** against the real proxy app; the states cert_pending, removing, busy, key refused and unreachable in the browser (covered by tests only); dark at 375 px and light wide; the deploy file's external network on a server; a changed domain setting moving routes.

**2026-11-27, planned:** the site kit and the AI builder ([AI-SITES.md](AI-SITES.md): 1.1 kit, 1.2 AI in pages, 1.3 JulOS assistant). Order: milestone 3 (automatic route, when the proxy app's milestone 7 is ready) first. Building goes slice by slice to Sonnet agents.

**2026-11-27: version 0.1.0 released** (tag `v0.1.0`, image `ghcr.io/juloc/pages:0.1.0`, public repository on GitHub). This chat is now the project's chief, release and deployment included; every release and deploy needs the owner's yes, asked right before. Deployment on the server is being done by the proxy app's chat with the owner's yes, from `deploy/stack/docker-compose.yml`. First use: replace the old Paperless-backup mini-site, which runs in a temporary container until then; its route moves to pages after the upload. Milestone 3 (the automatic route) comes later.

**2026-11-27, running:** pages 0.1.0 runs on the owner's server (stack from `deploy/stack`); the owner made his account; the first site (the old mini-site) is uploaded and published, with copies of its page at `privacy/` and `terms/` so the old links keep working (they now redirect to the folder with a slash). **0.1.1 deployed 2026-11-27** (the hand instruction shows the setting "Sites target"; set on the server). Deploys are done by this chat through the hub's terminal tile with the owner's yes. Unknown paths: built (per-site switch, off by default). Open: (3) no preview host set.


Updated 2026-11-25 by the project's own chat. Every session updates this page at the end of its work.

- **Scope agreed** (2026-11-24, confirmed 2026-11-25): [SCOPE.md](SCOPE.md). **Architecture** with the orchestrator's corrections: [ARCHITECTURE.md](ARCHITECTURE.md). Pushed to GitHub since 0.1.0.
- **Built:** the start app from base 0.3.4 (accent 215, `check-app.sh` clean).
  - **1a to 1c** sites and files: data, API, the pages (list, site with files, editor, limits, DE/EN).
  - **2a** the sites port (8081): split by local port first in the pipeline, lookup by host, headers and policy, files with ETag and ranges, one 404 for draft and unknown.
  - **2b** publish and unpublish as states, route info with the hand instruction, the `external` switch with its reason, the two settings (`pages.domain`, `pages.previewHost`) with a settings card.
  - **2c** the preview host: link token (once, 10 min), `__Host-preview` cookie only there, the draft at the root, `no-store`, `noindex`.
  - **2d** the pages: chips for state and route, publish and take back, preview button, the line when no preview host is set.
- **Milestone 2 proof by running** (two host names on localhost, `Host:` headers and `*.localhost`, see the list below): a published site answers under its host and not under another; a draft answers 404 there and shows in the preview; no site content on the app port; no app path on the sites port; dot-file, `../`, `%2e%2e` go nowhere; 51 MB gets 413; a site's script cannot reach the app (see "Probe"); expired link and expired cookie are refused (rows aged in SQL).
- **Tests:** 164 tests, all pass: unit tests (names, paths, types, limits, links, repair plan, the sites pipeline against a fake directory and a real folder, the preview host with a fake store, host settings) and two tests through the whole app with a real database (`scripts/test.sh` starts a throwaway PostgreSQL; without `BASE_TEST_DB` they are skipped).
- **Not checked:** the real file picker and folder upload; German text lengths in the new dialogs on a phone beyond what was looked at; the settings card was built but not looked at; the sites port over real HTTPS behind the proxy (the cookie is `Secure`, it worked on `http://*.localhost`, which browsers treat as secure); `ForwardedHeaders` are deliberately not applied on the sites port (the host comes from the `Host` header as the proxy passes it); the SQL of the preview store (expiry, single use) was checked by running, not by a unit test (no database in the unit tests).
- **The independent review of milestones 1 and 2 is worked in** (table at the end). Not pushed.
- **Milestone 4 (the hub)** done as far as it can be without a real hub:
  - Sign-in through the hub next to the own form, the hub card in the settings and the sign-out hand-over all come from the base (its tests: `HubSignInTests`, the flow against its test hub); this app adds nothing to them. Roles: the app knows only `admin`, so a hub person with any other role gets no access (the base's rule).
  - `/api/about` describes the app for real (id `pages`, name, description in two languages, icon `globe`, accent 215, start `/`, role `admin`). T: `The_app_describes_itself_and_the_accent_is_the_one_of_the_style_sheet` (also compares the accent with `--accent-hue`). R: `curl /api/about`.
  - Opening inside the hub's window: `HubFraming` (`Serving/HubFraming.cs`) names the hub's origin next to `'self'` in `frame-ancestors` and drops `X-Frame-Options` on the app port, only while a hub is connected (address, client, secret, switched on; 5 s memory). The sites port keeps `'none'` and DENY. T: `The_hub_may_frame_the_app_only_while_a_hub_is_connected_and_never_a_site` (without hub, with hub, sites port, hub switched off). "Open in a new tab" needs nothing.
  - **Not checked:** a sign-in against a running hub or the base's test hub (the test hub lives inside the base's test project; I did not copy it); the app inside a real hub window in a browser; the hub's own tile built from `/api/about`.
  - Found by looking at the pages: opening `#/settings` directly failed (the settings card used `failed` before it was defined); fixed. The history card showed the raw event names of the new audit entries; texts added.
  - Pictures looked at: settings wide light and phone dark; list of sites phone dark; site page phone light, wide dark; editor on a phone; the sign-in page was not looked at again.
- **Milestone 3 is designed, not built:** the section "Proxy app" of ARCHITECTURE.md follows the proxy app's contract (its ARCHITECTURE.md, section 11): door, key, states, reason codes, polling, limits, what the page shows. Points that do not fit are with the orchestrator. Waits for a building slot.
- **Next:** milestone 3 (the proxy app's client) starts after the independent review of the list below. Waits for the orchestrator.
- Depends on `caddy` 1.1 for the automatic route; the family's plan is in the hub's repository (`docs/BASE.md`).

## Probe: can a site's script reach the app? (2026-11-25)

Test site `probe` published, its script fetched `http://localhost:8080/api/sites` and `/api/health` with credentials. Result: **every request failed (`Failed to fetch`)**, blocked by the site's own policy (`connect-src` falls back to `default-src 'self' …`). Then the same script on a page **without any policy** (a throwaway static server on another port and another `*.localhost` name): a GET, a no-cors GET, a POST with `X-Base` and a no-cors POST all failed in the browser, and no site was created by the POST. The app's `Cross-Origin-Resource-Policy: same-origin` and the absence of CORS headers are the second layer. Not separated further (the Browser pane may block more than a normal browser does).

## For the security review

Doors: what can be reached, by whom, and where each rule is tested. `T:` is a test in `tests/Pages.Tests`, `R:` was checked by running.

**The two ports**
- The split is `app.MapWhen(ctx => SiteServer.IsSitesRequest(ctx), …)` in `Program.cs`, **before** `app.UseBase()`: port 8081 never meets the base's pipeline (no guard, no session, no `ForwardedHeaders`); port 8080 never serves site files except through the app's own routes. T: `The_sites_port_is_told_apart_by_the_local_port_and_nothing_else`, `Every_app_path_asked_on_the_sites_port_gets_the_site_answer_never_the_app`. R: `/api/health`, `/api/sites` on 8081 give the default 404; a site's host and path on 8080 give 404. **Not unit-tested:** "no site content on the app port" (needs the whole app and a database); it holds because the app has no route that reads `site_files` or the sites folder except the download of a file behind the session (`GET /api/sites/{id}/files/{**path}`, below).
- The compose file publishes both ports on `127.0.0.1` only; the Dockerfile opens `8080;8081`.

**The sites port (public, no sign-in)** — `Serving/SiteServer.cs`
- Host to site: only `<name>.<pages.domain>` with one label, only `state = 'published'`; a draft, an unknown name, a foreign host, an empty host and the preview host's own name all give the same default 404 (same status, body, headers) on a site's host; on the preview host the 404 is marked (finding 8, to be fixed). T: `A_site_does_not_answer_under_another_host`, `A_draft_and_an_unknown_name_give_exactly_the_same_answer`, `The_name_of_a_site_comes_from_the_host`. The host cache holds 5 seconds and at most 1000 entries (hostile names cannot fill memory); a change calls `Invalidate()`.
- Path: exactly one leading slash, then `SitePaths.Normalize` (no empty segment, no `.`/`..`, no dot-file, no backslash, no control character, no trailing dot or space, bytes limited) and then `SitePaths.Resolve` (must stay inside the site's folder). A file is served only if it is in `site_files` **and** on disk. T: `Dot_files_unindexed_files_and_ways_out_are_not_served`, `SitePathTests` (all), `Resolve_refuses_a_way_out_even_without_normalising`. R: `../`, `%2e%2e`, `.hidden`, `/api/health` give 404.
- Methods: GET and HEAD, else 405 with `Allow`. No `Set-Cookie` on any site answer. T: `Only_get_and_head_and_never_a_cookie`.
- Headers on every answer (also 404, 301, 405): `nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`, CSP `default-src 'self' 'unsafe-inline' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'none'`, `CORP: same-origin`, empty `Permissions-Policy`, `Cache-Control: no-cache`. The per-site switch `external` adds only ` https:` to `default-src`. T: `Every_kind_of_answer_carries_the_headers_and_the_policy`, `The_switch_widens_only_the_source_lists`.
- Content type from the extension list only (`ContentTypes`); anything else is `application/octet-stream` with `Content-Disposition: attachment`. T: `An_unknown_type_is_a_download_and_ranges_and_etags_work`, `The_type_comes_from_the_extension_list`. Known gap: an `.svg` or `.html` of a site runs script on **its own origin** (inline allowed by the policy); the decision "a site is as trusted as its one author" is in ARCHITECTURE.md (shared registrable domain).
- Folder without slash gives a 301 to the slash, with the query kept; the target is built from the already normalised path (`raw + "/"`), no host from the request.

**The preview host** — `Serving/Previews.cs`, table `previews`
- Only the host equal to `pages.previewHost` (compared as sent, lower case). Link `/_preview/<token>`: 256-bit token, **only its SHA-256 is stored**, valid 10 minutes, used once (`delete … returning`), turns into a session token (same lifetime) in cookie `__Host-preview` (`HttpOnly; Secure; SameSite=Lax; Path=/; Max-Age=600`, no `Domain`). Without a valid cookie: a 404 that **differs** from the default 404 (it carries the `no-store` and `noindex` marks, see finding 8). Answers carry `no-store` and `noindex`. Expired rows are removed on the next insert.
- T (fake store): `No_path_on_the_preview_host_answers_without_a_valid_cookie`, `A_link_sets_the_cookie_once_and_the_draft_shows_at_the_root`, `A_session_shows_its_own_site_and_never_another`, `The_cookie_and_the_link_path_mean_nothing_on_any_other_host`, `Without_a_preview_host_there_is_no_preview`. R (real database): the redeem and the session lookup, an expired link and an expired cookie are refused, the cookie on another host is ignored, `Set-Cookie` attributes as listed. **Not unit-tested:** the SQL of `PreviewStore` itself.
- The one exception to "the sites port sets and reads no cookie"; reason in ARCHITECTURE.md (Serving item 6).

**The app API (port 8080, behind the base's guard, role `admin`)**
- Every route of `/api/sites…` is in one group with `.RequireRole("admin")` (the only role of the app); `ctx.Person().UserId` scopes every statement (the owner is in each SQL `where`); the files routes first look the site up for that person. Not tested here (the base tests the guard); **no test in this repository asserts that every `/api/sites` route needs the role**, a review should read `SiteEndpoints.cs`.
- Upload `PUT /api/sites/{id}/files/{**path}`: `.WithMaxBody(50 MB)` (the guard answers 413 for a larger body, R: 51 MB gets 413), then the streaming counter against 50 MB per file, 200 MB and 2000 files per site, temp file `.upload-<guid>` in the same folder (a dot-file, never indexed or served), rename into place, one transaction that books the file and the totals, per-site lock. T: `Limits`, path tests. R: 51 MB, dot-file, `..%2F` refused. Paths: `SitePaths.Normalize` first, `Resolve` second; a file cannot sit where a folder is (`path_conflict`).
- Reading a file back (`GET …/files/{**path}`) always sends `application/octet-stream`, `Content-Disposition: attachment`, `nosniff`: a file of a site is never shown as a page on the app's origin.
- Names of sites: lower case letters, digits, dash, 1 to 40, not starting or ending with a dash, a default list of reserved names plus the setting `pages.refusedNames`. T: `SiteNameTests`.
- Settings: `pages.domain`, `pages.previewHost` (instance scope, so the base's `/api/instance-settings` needs `admin`) are checked by `SitesSettings.IsHost` (lower case host, optional port). T: `Host_settings_are_checked`.
- `POST /api/sites/{id}/preview` returns `{scheme}://{previewHost}/_preview/{token}`; the scheme comes from the request (the base's forwarded-proto handling when the proxy is trusted).

**Data on disk and in the database**
- Folder `<BASE_DATA>/sites/<site id without dashes>/…`, built only from a `Guid`. The index (`site_files`) is the truth for limits; a start-up repair of differences is **not built** (listed in ARCHITECTURE.md as intended).
- Deleting a site deletes the row (cascade to `site_files` and `previews`) and then the folder.

**Known gaps, said out loud**
- All drafts share the one preview origin (finding 1); accepted for 1.0 with one author, see ARCHITECTURE.md.
- The pipeline tests run in memory (`TestServer`, the local port set by a filter from a header), not over real sockets; the real ports were checked by running.
- The sites port limits only the number of requests at the same time (64, then 503) and has its own pool of 10 connections; a limit per address is the proxy's job (the app does not see the visitor's address, it does not apply forwarded headers on that port).
- `Cross-Origin-Resource-Policy: same-origin` on sites means other sites cannot hotlink their images; deliberate.
- Unicode paths are compared byte for byte (invariant globalization): two names that look alike are two files.

## Findings of the independent review (2026-11-25) and what became of them

Commits: text corrections d68309f; the serving code with all points below in one commit (the points touch the same few files); the pipeline test in its own. `PipelineTests` needs a database (`scripts/test.sh`).

| # | Finding | Fix | Test | State |
|---|---|---|---|---|
| 1 | All drafts share one preview origin | `Clear-Site-Data: "storage"` on the redeeming redirect; `worker-src 'none'` on previews; 404 to any request with a `Service-Worker` header on the preview host; only GET redeems; the open-tab case accepted for 1.0 (ARCHITECTURE.md) | `A_found_preview_has_no_worker_and_clears_the_storage_of_the_last_draft`, `Nobody_registers_a_service_worker_on_the_preview_host`, `Only_get_uses_a_link_up`. R (browser): after the redirect `localStorage` and IndexedDB of the earlier page on that host were gone and the cookie was kept; **a registered worker could not be tried**: the Browser pane refuses every service worker, also the app's own ("unknown error when fetching the script") | done; worker removal not seen |
| 2a | Personal paths in docs | removed | grep | done |
| 2b | Default refused names are the owner's subdomains | generic list in code (`www api admin mail ftp mta-sts autoconfig autodiscover wpad pages`), the label of the preview host added at run time, the rest in `pages.refusedNames` (empty) | `The_default_list_is_generic_and_names_no_app_of_the_family`, `Reserved_names_are_refused` | done |
| 3 | Port split fails open | both ports bound in code (`ConfigureKestrel`), the Dockerfile has no port variable; 8081 sites, 8080 app, any other port 404; `UseRouting()` written after the two branches; 421 on the app port for the preview host and for the host of an existing site | `Only_the_two_ports_are_something_and_any_other_is_nothing`, `PipelineTests` (421, port 9999 and 0) | done |
| 4 | Index and folder can drift apart | booking (rows, totals, rename) with a token of its own (1 minute) once the body is read; start-up repair removes unbooked files, `.upload-*`, rows without a file, folders of gone sites | `SiteRepairTests` (5). R: stray file, leftover and orphan folder removed at restart, logged | done |
| 5 | A move keeps the old content type | type from the path when serving and when listing | `The_type_comes_from_the_path_not_from_what_was_stored` | done |
| 6 | `external` widens more than it says | five lists one by one (`img`, `font`, `style`, `media`, `script`), `connect-src 'self'` and `frame-src 'self'` always; the app says what it allows | `The_switch_widens_only_the_five_source_lists_and_never_connect_or_frames` | done |
| 7 | Host cache keeps junk keys | a host that can never be a site is not looked up or kept; length cap 253; cache cleared at 1000 entries | `Hosts_are_compared_without_case_port_and_trailing_dot`, `The_name_of_a_site_comes_from_the_host` | done |
| 8 | Preview 404 differs from the default | the marks only with a found session; sentence corrected | `The_preview_host_without_a_session_answers_exactly_like_any_other_404` | done |
| 9 | Redirect writes the decoded path | `PathString.ToUriComponent()`. R (browser): `/d%C3%B6k%C3%BC` went to `/d%C3%B6k%C3%BC/` and showed the page (whether the old code failed was not tried) | `A_non_ascii_folder_redirects_with_the_encoded_path` | done |
| N1 | `Permissions-Policy: ""` | a real list (as the base) | `Every_kind_of_answer_carries_the_headers_and_the_policy` | done |
| N2 | Port in `Host` | stripped for compare, also in the settings (so `localhost:8081` still works) | `The_port_of_the_host_is_not_part_of_the_name_and_a_forwarded_host_means_nothing` | done |
| N3 | Silent 500 | logged (the exception only, never host, path or content) | none (a log line) | done |
| N4 | Audit | entries `site.publish`, `site.unpublish`, `site.delete`, `pages.settings` in the base's audit; the settings go through `PUT /api/pages-settings` (the card uses it) | R: not looked at in the history card | done, not looked at |
| N5 | Symlinks | `ResolveReal`: a file or any folder on the way that is a link is not used (serve, write, read back, move, delete); the repair does not follow links | `A_path_through_a_link_is_not_resolved`, `A_link_inside_a_site_folder_is_neither_followed_nor_removed` | done |
| N6 | `_settings` struct | immutable object reference | none (a refactor) | done |
| N7 | Lookup racing an invalidate | version counter: a result is only kept if no invalidate happened meanwhile | none (hard to provoke) | done, untested |
| N8 | Lock on delete, folder move over the limit | delete takes the site's lock; a folder move checks every new path | none for the lock; move: not tested | done, partly untested |
| N9 | Pool and limit of the sites port | own pool of 10 connections, at most 64 requests at once (503 with `Retry-After`); no per-address limit (reason in the known gaps) | `A_busy_sites_port_tells_visitors_to_come_back` | done |
| N10 | SVG from elsewhere | `sandbox` in the policy of every `image/svg+xml` answer | `A_vector_picture_is_sandboxed_and_a_page_is_not` | done |
| N11 | Dockerfile port, read-only root | `EXPOSE 8080 8081`; `read_only: true` with `/tmp` as tmpfs; the app started healthy and wrote only to the volume | R | done |
| + | Test through the real pipeline with a database | `PipelineTests` (2 tests) | see above | done |
| + | Forwarded headers on the sites port | written in ARCHITECTURE.md: not applied; the proxy must pass the original `Host`; `X-Forwarded-Host` and `Forwarded` are ignored | `The_port_of_the_host_is_not_part_of_the_name_and_a_forwarded_host_means_nothing` | done |
| base | The base's session cookie loses `__Host-` without HTTPS | for the base (the orchestrator) | | not ours |

**2026-12-05, slice P2 of the move is built on branch `move-1.0`** (not merged, not released): every screen is a server page that works without script, the route state is a live region, the walkthrough runs (details, stopgaps and what is left in [MOVE-1.0.md](MOVE-1.0.md), "P2 done"). Still to do: P3 (clean) and P4 (product page).
