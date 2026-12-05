# Moving pages to base 1.0 (plan)

Status: **planned 2026-12-01, updated 2026-12-02 for base 1.1.0, retargeted 2026-12-05 to 1.4.0, then to base dev (2.0.0 at the end); P0 and P1 done on branch `move-1.0`, P2 to P4 open.** The target is **base dev** (2.0.0-dev.1, synced to `e2a9de5`, no tag; the release will be 2.0.0; not 1.0.x, and not 1.1.0, which broke the pages for administrators). Before the move is merged the copy is synced again to the 2.0.0 tag. Building starts only after the app `finance` has finished its own move (one app at a time) and with the owner's go. Planned on Opus; every slice is built by a Sonnet agent (C-20) from the brief below, then reviewed, run and looked at before it is merged into `dev`. This page is a work note: it goes away when the move is done.

## What changes and what does not

- **Changes:** the whole interface of the app (port 8080). Base 1.0 has no JavaScript kit and no JSON endpoints for pages any more: every screen becomes a C# page rendered on the server that works without script (PAGE-01), every endpoint becomes a service in three layers (`Data`, `Logic`, `Service`, SVC-01), texts move to `Texts/de.txt` and `en.txt`, each page keeps a budget of 3 service calls, 3 database trips, 100 kB and 30 ms (PERF).
- **Does not change:** the sites port (8081) and the preview host: their own small pipeline (`Serving/`), branched off by the local port **before** `UseBase` (base 1.0 still lets the app make the four calls itself, so the branch stays first). The database schema: no migration is changed. The site folders on disk. The proxy client's engine (`Proxy/`), only its settings and its screen move.
- **Gets simpler:** `Serving/HubFraming.cs` goes: base 1.0 allows the connected hub's origin as a frame ancestor itself (`SecurityHeaders.CspFramedBy`, "embeddable").

A trial run of `scripts/migrate-1.0.sh` on a throw-away copy (2026-12-01) worked: base 0.3.4 to 1.0.1, 141 texts converted, 19 endpoints to become services, 37 text keys renamed to lower case, 3 timer tricks in the script (the route polling), 10 findings of `check-app.sh` (Compose not minimal, the database port, 0.x leftovers, the system clock read in 3 files, no Dockerfile health check, README without Install and screenshot).

## The screens of 1.0

| Address | What | Parts of the base |
|---|---|---|
| `/` | the sites: name, state chip, route chip, files and size; "Neue Seite" | table (rows as cards on a phone), chips, toolbar |
| `/sites/new` | name of a new site | form page |
| `/sites/{id}` | one site: publishing (state, route state with reason, certificate date, publish / take back, ask again, check now, preview), files (table; row actions edit, download, move, delete), upload, new file, the limits (meter), its switches (`external`, `fallback_index`), rename, delete | table, FileDrop, meter, PostButton, chips, SettingsGroup, LiveRegion |
| `/sites/{id}/edit?path=` | the text editor (a textarea, saved by a form post) | form page, `MaxBody` |
| `/sites/{id}/move?path=` | rename or move a file or folder | form page |
| `/sites/{id}/download?path=` | a file as a download, never as a page of the app | a page that answers a file (or a raw door) |
| `/settings` | the app's own settings: domain, preview host, sites target, and the proxy app (address, key kept secret, switch, "Test" with "n of max routes") | SettingsGroup, the base's settings pages beside it |

- **Deleting** goes through the base's confirmation (`/confirm`); deleting a site is a step-up where the base asks for one.
- **The route state while it waits** was polled by script every few seconds; in 1.0 it is a `LiveRegion` on the site page that the route job updates through `LiveHub.PublishRegion` after it changes a state (no timers in the page). Without script the page shows the state of its load and "Jetzt prüfen".
- **The preview** is a form with `target="_blank"` that posts to `/sites/{id}/preview` and is answered with a redirect to the one-time link (works without script).
- **Upload of a folder:** the base's `FileDrop` has no folder choice yet; the base adds a `Folder` option in 1.0.2. Until then a stopgap in pages (C-14, marked with a comment naming the base), its shape sent to the base chief when it works. Check by running what Chromium and Firefox put in the multipart file name. The path is untrusted: normalised to `/`, refused for `..`, a leading `/`, a drive letter, `\\`, NUL, control characters and empty segments (today's `SitePaths.Normalize` plus a depth cap), with caps on the depth, the number of files and the total size, and the page's `MaxBody` set to that total. Tests with `../x` and `/etc/x`.

## Slices (each: a Sonnet brief, runnable at its end, tested, looked at, merged into `dev`)

| Slice | Content | Done when |
|---|---|---|
| **P0** move | `scripts/migrate-1.0.sh` on branch `migrate-1.0`; the definition and the four calls in a host class (id `pages`, roles `admin` with permissions `sites.read`, `sites.write`, `settings.write`), the sites branch first; builds | the app starts, the base's own pages (sign-in, account, people, settings) work, the sites port serves as before (the existing `SiteServerTests` pass) |
| **P1** services | every endpoint of the report becomes a service in `Service/` with the SQL moved as it is into `Logic/` (today's `SiteStore`, `SiteFileStore`, proxy settings); the system clock read in 3 files goes to `TimeProvider` (CODE-05); unit tests stay, the pipeline tests ask services | all tests green; `check-app.sh` shows no CODE-05 |
| **P2** pages | the screens above, with page styles from today's `app.css` (`Pages/<Name>/<Name>Page.css`), texts in both files, the folder upload stopgap, the live region | every screen at 375 / 820 / 1440 px, light and dark, with and without script (`tools/walkthrough.sh`); budgets held (`PageBudgetTests` with `budget-seed.sql`) |
| **P3** clean | `wwwroot/app.js`, `i18n/`, `index.html`, the 0.x worker removed; Compose minimal and the database without a port (OPS-01/02); Dockerfile with `HEALTHCHECK` as `new-app.sh` writes it; CI as `new-app.sh` writes it, triggers `main` and `dev`, actions pinned by hash, Dependabot monthly | `base/tools/check.sh` says `check: green` |
| **P4** product page | README by DOC-01 to DOC-05 (English, Install from nothing, screenshots with made-up data made by `tools/walkthrough.sh --pictures`), `docs/LESSONS.md`, the release notes | the README reads as a product page |

## Risks and how they are met

- **The sites port must stay first and untouched** (agreed with the base chief, `docs/DECISIONS.md`). P0 keeps `MapWhen` before `UseBase` and the existing tests of the port and of the preview pass unchanged; a test asks every page address of 1.0 on the sites port and expects the site's 404.
- **Uploads of 50 MB through a form post** instead of a raw `PUT`: the page declares `MaxBody = 50 MB`; the file store keeps streaming with the limits (it reads the form's file stream, not a buffer). Checked with a 51 MB file (refused) and a 49 MB file (taken).
- **The data on the server stays as it is** (no migration changes); the old version can be started again from its tag.
- **Base lacks a part:** reported to the base chief at once, built here as a marked stopgap (C-14).

## Open for the owner

- The order of versions: release 0.2.0 (the automatic route, still on base 0.3.4) first and test it against the real caddy, then move; or move first and release both together as 1.0.

## Changes for base 1.1.0 (2026-12-02)

- **Folder upload:** no stopgap any more; `FileDrop { Folder = true }` and `UploadPaths.Read(files, field, limits)` (base 1.0.2) do the path checks; pages still runs each path through `SitePaths` and the site limits, and keeps the tests with `../x` and `/etc/x`.
- **Connect without pasting keys:** pages is the first asking app for the proxy app. The proxy settings card goes; the administrator uses the base's `/settings/connect` ("another app", the proxy app's address, the routes scope), and pages reads the key with `AppConnections.GetAsync(origin)` instead of its own `pages.proxy.key`. Until the proxy app offers the granting half, pages keeps reading the key pasted today (migration: if `app_connections` has the proxy app, it wins; else the old setting). The address the client calls stays the internal one (`http://caddy-app:8080/api/apps/v1`); the connect page needs the proxy app's public origin, and the exchange goes to it (base's note "not built: an inner address for the exchange" applies if the server cannot reach that origin from inside).
- **Layout:** layers with one folder per topic (`Data/Sites`, `Service/Sites`, `Pages/Sites`, `Service/Proxy` …); `Integrations/Proxy` for `HttpProxyClient`; `Workers/` for `RouteJob`; the sites port's own pipeline stays in `Serving/` (an own top folder: `check-app.sh` warns until base 1.2; decision to make with the base chief before 1.2, or move it under `Integrations/`/a declared part).
- **The look (Lavender crisp, the pill):** pages' own CSS is small; check nothing sits at the bottom where the pill is; the "Neue Seite" action becomes the pill's "+".

## P0 done (2026-12-05, branch `move-1.0`, base 1.4.0)

- `scripts/migrate-1.0.sh ../pages` (release v1.4.0, not `--head`) needed `--force`: the check of `base/MANIFEST` failed only because Git on Windows checked the files out with CRLF (every file differs by line ending only; checked by hand with the CR removed). The script made its own branch `migrate-1.0` from the branch it found; it was renamed to `move-1.0`. Its report is [migration-1.0.md](migration-1.0.md) (a work note; goes away at the end of the move).
- `Program.cs` became `src/Pages/PagesHost.cs` (`PagesHost.Options`, `Build`, `StartAsync`, `PagesProgram.Main`), in the style of the start app. Id `pages`, icon `globe`, hue 215, role `admin` (holds all); the permissions `sites.read`, `sites.write`, `settings.write` are constants in `PagesHost.Perm` for P1/P2 (no page or service names them yet). The migration set is still named `app` (20 migrations applied on a fresh database: 16 of the base, 4 of the app). `Embeddable = true` replaces `HubFraming` (file removed); `/api/about` shows `"embed":{"hub":false}` until a hub is connected.
- The sites port is as before: both ports in code, `MapWhen` on `Connection.LocalPort` for the sites and for "neither", then the 421 middleware for site hosts, then `UseRouting`, `UseBase`, `MapBase`. Change: `StartBaseAsync` and `SiteRepair` now run in `StartAsync` (after the pipeline is built), not before it.
- `MapSites` and `MapProxy` (the 0.x JSON endpoints, 22 + 118 compile errors against base 1.x: `RequireRole`, `ctx.Person()`) are removed from `SiteEndpoints.cs` and `ProxyEndpoints.cs`; the records and the `RefusedSetting` key stay. The bodies are in git (branch `dev`) for P1. `RouteOf` and `CheckName` went with them; P1 must write them again as services.
- `RunCommandAsync` (the `health` command of the container) is gone from the base: the Dockerfile `HEALTHCHECK` (P3) uses the base template's.
- Still 0.x and not touched (P1 to P3): `wwwroot/` (`app.js`, `index.html`, `i18n/`, `sw.js`, manifest; the old files are served as static files, `/` answers 404 because there is no page yet), `Sites/`, `Proxy/`, `Serving/` outside the layers, the clock in 3 files (CODE-05), Compose, Dockerfile healthcheck, README.
- Checked: `dotnet build` is green; `scripts/test.sh` (throwaway PostgreSQL): 211 tests, 200 passed, 0 failed, **11 skipped** with the reason "rewritten in P1" (5 in `PipelineTests`, 6 in `RouteWiringTests`: they used the 0.x JSON API; the port-split tests in `PipelineTests` are among them, `SiteServerTests` covers the sites branch meanwhile). Started by hand on a throwaway database: `/setup`, `/api/health` and `/api/about` answer 200, `/sign-in` and `/account` redirect to setup (303), the sites port answers 404 for an unknown host. **Not checked:** signing in, `/account`, `/settings` and the people page after a setup (no account made), the look at 375 px and wide, the 421 answer for a real site host (its pipeline test is skipped), the Docker image build.

## P1 done (2026-12-05, branch `move-1.0`, base dev 2.0.0-dev.1 synced to `e2a9de5`)

- **Base:** the copy was synced from the base's working tree (`sync-base.sh --head`, no tag exists for 2.0.0-dev.1) in its own commit; nothing in the app broke (the changelog's open 2.0.0 section changes nothing for an app that changes nothing). `.gitattributes` (`* text=auto eol=lf`) is in its own commit, so `base/MANIFEST` matches on Windows; no file needed renormalising.
- **Layout:** `Data/Sites` (records), `Data/Proxy` (DTOs), `Logic/Sites` (`SiteStore`, `SiteFileStore`, folders, paths, names, limits, repair, plus `PagesSettingsStore`, `RouteViews`), `Logic/Proxy` (engine, pacing, route store, proxy settings), `Service/Sites` (16 services), `Service/Settings` (5), `Integrations/Proxy` (client, models, the one `HttpClient`), `Workers/RouteJob`. `Serving/` (the sites port) stays: `check-app.sh` warns once (SVC-01, a warning until base 1.2), agreed exception.
- **Services:** list, get, create, update (name, external, fallback index), delete, publish, unpublish, preview link, route state, route ask, route check, files list, file read, file write, file delete, file move; pages settings read and update; proxy settings read, update (address and switch), change key, test. Reads need `sites.read`, writes `sites.write`, the settings `settings.write`. Step-up: `DeleteSite` and `ChangeProxyKey` (the key was part of the old `PUT /api/pages-proxy`; it is its own service now so one proof covers exactly it). All are `[NoTool]`. `ReadSites` and `ReadSite` are plain reads; the rest are `Execute` around the old stores (see DECISIONS.md), so a page that calls them declares its `[Budget]` in P2.
- **Clock (CODE-05):** `HttpProxyClient` and `SiteDirectory` take a `TimeProvider`; `check-app.sh` has no CODE-05 finding. The proxy client is registered with `TryAdd` in `Integrations/Proxy` so a test's stand-in wins.
- **Tests (212 run, 212 passed, 0 failed, 0 skipped):** the 11 skipped tests are rewritten against the services through `AppKit` (copied from the base template, with a port filter, the sites folder and the route job left out); `PageBudgetTests` and `budget-seed.sql` are in (10 000 sites); the test database variable is now `BASE_TEST_DB`. `PageBudgetTests` returns at once while the app has no page (P2 removes that line). The old `HubFraming` test became a test that the sites port frames nothing.
- **Left for P2/P3/P4 (`check-app.sh`):** `wwwroot/app.js`, `i18n/`, `index.html` (CODE-07), Compose not minimal and the database port (OPS-01/02), Dockerfile `HEALTHCHECK` (OPS-04), README screenshot (DOC-04), the `Serving/` layout warning. P2: every page, `[Budget]` for the `Execute` services, the live region, `Texts/tools.en.txt` is not needed while all services are `[NoTool]`.
