# State: where pages stands

Updated 2026-11-25 by the project's own chat. Every session updates this page at the end of its work.

- **Scope agreed** (2026-11-24, confirmed 2026-11-25): [SCOPE.md](SCOPE.md). **Architecture** with the orchestrator's corrections: [ARCHITECTURE.md](ARCHITECTURE.md). Nothing is pushed.
- **Built:** the start app from base 0.3.4 (accent 215, `check-app.sh` clean).
  - **1a to 1c** sites and files: data, API, the pages (list, site with files, editor, limits, DE/EN).
  - **2a** the sites port (8081): split by local port first in the pipeline, lookup by host, headers and policy, files with ETag and ranges, one 404 for draft and unknown.
  - **2b** publish and unpublish as states, route info with the hand instruction, the `external` switch with its reason, the two settings (`pages.domain`, `pages.previewHost`) with a settings card.
  - **2c** the preview host: link token (once, 10 min), `__Host-preview` cookie only there, the draft at the root, `no-store`, `noindex`.
  - **2d** the pages: chips for state and route, publish and take back, preview button, the line when no preview host is set.
- **Milestone 2 proof by running** (two host names on localhost, `Host:` headers and `*.localhost`, see the list below): a published site answers under its host and not under another; a draft answers 404 there and shows in the preview; no site content on the app port; no app path on the sites port; dot-file, `../`, `%2e%2e` go nowhere; 51 MB gets 413; a site's script cannot reach the app (see "Probe"); expired link and expired cookie are refused (rows aged in SQL).
- **Tests:** 134 unit tests, all pass (names, paths, types, limits, the sites pipeline against a fake directory and a real folder, the preview host with a fake store, host settings).
- **Not checked:** the real file picker and folder upload; German text lengths in the new dialogs on a phone beyond what was looked at; the settings card was built but not looked at; the sites port over real HTTPS behind the proxy (the cookie is `Secure`, it worked on `http://*.localhost`, which browsers treat as secure); `ForwardedHeaders` are deliberately not applied on the sites port (the host comes from the `Host` header as the proxy passes it); the SQL of the preview store (expiry, single use) was checked by running, not by a unit test (no database in the unit tests).
- **Now:** an independent security review of milestones 1 and 2 is running (read only); its findings go before everything else. Nothing is built until then.
- **After the review (not started):** (1) a test that spans the real pipeline with a database (port split, one published and one draft site, the preview); (2) a simple limit per address on the sites port, or a written reason why the proxy in front is enough; (3) forwarded headers on the sites port: write down which host the proxy must pass and what the app does when it gets a forwarded host instead.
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
- The port split fails open: only 8081 is "sites", any other port is the full app, and the ports come from an environment variable in the Dockerfile (finding 3, to be fixed).
- "Refuse symlinks" (ARCHITECTURE.md) is a plan, not code: a path whose file or parent is a link is not refused yet. Nothing in the app creates a link.
- All drafts share the one preview origin (finding 1); accepted for 1.0 with one author, see ARCHITECTURE.md.
- No automated test spans the real pipeline (port split plus database); the unit tests use a fake directory and a fake preview store.
- The sites port does not rate-limit; a visitor can ask many times (the proxy app's flood protection is meant for that).
- `Cross-Origin-Resource-Policy: same-origin` on sites means other sites cannot hotlink their images; deliberate.
- Unicode paths are compared byte for byte (invariant globalization): two names that look alike are two files.

## Findings of the independent review (2026-11-25) and what became of them

Text corrections done on the day of the review; code waits for the orchestrator's go (building slots). One commit per point, with a test where possible.

| # | Finding | Fix | Test | State |
|---|---|---|---|---|
| 1 | All drafts share one preview origin (service worker, open tab) | `Clear-Site-Data: "storage"` on the redeeming redirect; `worker-src 'none'` on the preview host; 404 to `Service-Worker: script`; only GET redeems; rest accepted for 1.0 and written in ARCHITECTURE.md | planned | text done, code open |
| 2a | Personal paths in docs | removed | none | done |
| 2b | Default refused names are the owner's subdomains | generic names in code, the rest in `pages.refusedNames`, own label and preview label at run time | planned | open |
| 3 | Port split fails open | bind both ports in code, other ports 404, `UseRouting` written down, 421 on the app port for site and preview hosts | planned | open |
| 4 | Index and folder can drift apart | book with own token, start-up repair (also `.upload-*`) | planned | open |
| 5 | A move keeps the old content type | derive from the path | planned | open |
| 6 | `external` widens more than it says | list directives one by one, keep `connect-src` and `frame-src` `'self'`, say it in the app | planned | open |
| 7 | Host cache keeps junk keys | do not cache impossible hosts, cap length | planned | open |
| 8 | Preview 404 differs from the default | marks only after a session is found | planned | open (sentence in this file corrected) |
| 9 | Folder redirect writes the decoded path | encoded path | planned | open |
| N | Notes (Permissions-Policy, port in `Host`, log 500s, audit entries, symlinks, `_settings` struct, invalidate by version, lock on delete, SVG sandbox, Dockerfile port, read-only root) | each in its own commit | planned | open |
| + | Test through the real pipeline with a database; limit and own pool for the sites port; forwarded headers on the sites port (which host the proxy passes) | with the above | planned | open |
