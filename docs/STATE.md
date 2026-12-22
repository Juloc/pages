# State: where pages stands (hand-over page)

Every session updates this page at the end of its work. Short on purpose; the full log up to 2026-12-07 is in the history file at the end.

## Where it stands

- **Live on the server: 1.0.1-dev.4** (base 2.0.1-dev.43; linked to JulOS; one hub account, the old local admin was removed after both sites moved; the name heals at the next central sign-in, not checked). The tool door is in use: a write token and `replace_site_files` set to Free by the owner; a script replaces the files of one published site; checked end to end live. Not checked: the 60 calls per minute and the bad-token lock, the AI tools row at 375 px. Freeze: only bugs and security until the next plan step. Open: one site shows "route missing" (its route was set by hand at the proxy).
- **Look of dev, 2026-12-16** (walkthrough, base 2.0.1-dev.43, all pages at 375 and 1440, light and dark): no page wider than its window, no layout shift worth noting, no console error or failed request, sign-in behaviour ok. Reported only: the row menu button of the file table reaches 9 to 14 px over the table's clipping edge (not visible in the pictures; the menu opened fine on the phone on 2026-12-15). Nothing was built.
- **Store:** `store/install.json` in tag `v1.0.0-dev.1` carries the running stack's volume layout; the image is public on ghcr; Pages is in the JulOS store catalog. Taking over the running stack is the docker-app chat's work (two gaps reported to it).
- **Owner, 2026-12-11:** no rebuild of the interface, only the store integration (the phone-view draft is not built). **2026-12-13:** continue the user test (handover `user-test-brief.md`), fixes on `dev`, deploys only with his yes.
- **`dev` is the 1.0 move, complete (P0 to P4 merged, 2026-12-07):** base dev 2.0.0-dev.1 at the time (now 2.0.0-dev.68); services in layers (`Service/Sites`, `Service/Settings`), every screen a server page that works without script, the route state a live region, upload with folders, preview, settings; old 0.x interface removed; Compose and Dockerfile from the base template (health check in the image); CI pinned; Dependabot monthly; README as product page; `docs/DEVELOPMENT.md`, `docs/LESSONS.md`, changelog entry 1.0.0. Details: [MOVE-1.0.md](MOVE-1.0.md).
- **Fix round 1 (2026-12-06, on `dev`):** rename data loss fixed (commit first, then move; the repair heals by hash and quarantines instead of deleting). The quarantine folder `/data/sites-quarantine` is never emptied by the app: a person looks at it and removes it by hand. Open from the audit (low): an overwrite whose commit fails has already replaced the old file.
- **Feature state:** sites and files, the sites port (8081, public, split by local port first in the pipeline), publish/unpublish, preview host, `external` switch, the proxy-app client (automatic route, built in 0.2.0 and live since 2026-12-01), hub sign-in from the base. After 1.0 are planned: the site kit and AI builder ([AI-SITES.md](AI-SITES.md)) and connect without key pasting (base 1.1 part, caddy offers the granting half).
- Scope: [SCOPE.md](SCOPE.md); design: [ARCHITECTURE.md](ARCHITECTURE.md); decisions and stopgaps: [DECISIONS.md](DECISIONS.md).

## Next step

**2026-12-22 (branch `feat/zip-upload`):** one ZIP on the upload box is unpacked (base `ZipFiles`, `FileDrop.Zip`), all or nothing: `SiteUpload.AllOrNothing` holds the files against the site's limits and names before the first write. Caps as for a folder (500 files, depth 10), 50 MB a file, 200 MB in all. Base hides the drop's hint lines on phones and narrow screens, so ZIP is not named there. A request cancelled while files are being written leaves those written (one state, undo takes them back). Not merged, not live.

**2026-12-22 (branch `feat/qr-and-404`):** a site's own `404.html` (status 404, sites port and preview); the tab Address says whether there is one and shows base's QR code of a published address (`PanelRow`); `read_site` answers `ownNotFoundPage`. Looked at with `walk-gh` at 375 and 1440, light and dark. Not merged, not live.

**2026-12-22 (branch `feat/site-tiles`):** the start page shows the sites as tiles (`SiteTile`, draft B of the owner). Migration 007: a state keeps who made it (`site_versions.actor`: page, script, ai); older tool states show only the time, and an AI with an access token counts as a script. Missing in base: a card grid that takes as many tiles as fit (`WidgetGrid` gives 1 or 2 columns) and a card with a stretched link (used: `media-link` and `dd`). Left out: the menu of a tile and the switch to a table (base part). Not merged, not live.

**2026-12-22 (branch `feat/site-tabs`, on top of `feat/ai-tools`):** the page of a site has the tabs files (`/sites/{id}`), states (`/sites/{id}/states`, one state under `/states/{state}`) and address (`/sites/{id}/address`); deleted sites under `/deleted`; `SitePage.css` is gone. Base has no text diff part used yet: a state lists paths only. Looked at with the walkthrough at 375 and 1440; not merged, not live.

**2026-12-22 (branch `feat/ai-tools`, on top of `feat/site-versions`):** every action on one's sites is a tool of the base's door (ARCHITECTURE.md, "Tools for an AI"); `delete_site` moves a site to a bin for 30 days (migration 006, `RestoreSite`, `SiteBinWorker`), no step-up any more. No new page or button: a delete from the page has no way back in the interface yet, a delete by an AI is restored on "what my AI did". Not looked at in a browser.

**2026-12-22 (branch `feat/site-versions`):** states of a site (migration 005, `SiteVersionStore`, `SiteRestorer`, tools `read_site_versions`, `read_site_change`, `undo_site_change`, `restore_site_version`; `replace_site_files` names its undo). No page yet (tab "Stände" is the next slice); not merged, not looked at in a browser, no real-disk volume test.

**2026-12-15 (81ed809):** base 2.0.1-dev.30 (built by this chat in base, C-14); `PreviewButton` stopgap gone (`PostButton.NewTab`); ONE upload box that sends on choosing (files and folders; one folder alone is the site, several keep their names); limits in decimal bytes (the meter said 210 MB). Looked at locally at 375 and 1440, light and dark: upload sends and lists, preview form opens a new tab, download, row menu, state line. Not checked: a real OS folder drag; the live app (still 1.0.0-dev.1). Tests fake the step-up press through `RequestScope.ConfirmByButton` by reflection; ask base for a public test hook. Base look faults still open (toast covers the top while it shows).

**2026-12-13 (7ba62b1):** base 2.0.1-dev.9, download through the base (stopgap `SiteDownload` gone), V-3 person clean-up, S-1 own-host refusal, G-2 (the repair restores the booked version of an overwrite cut by a crash); full GitHub check green for both merges; looked at on 2026-12-15.
**Next, in this order:** 1) look at dev in a browser (375 and 1440, light and dark): row menu, state line, upload dialog, proxy card, the own-host refusal in the settings, a download; 2) G-4: ask the base chief about `HostMemory`/`SingleFlight`.

**On `dev` (c041b5b and after):** user-test round 1, base 2.0.0, round 2 of the owner's choices (a tap on a file opens the editor or the download, other actions in a row menu, the file page gone; one state line "Entwurf, nur du siehst sie." / "Online unter <address>", one badge in the list) and the fixes of the review of 2026-12-13 (`docs/reviews/2026-12-13-FIXES.md`). The full check with walkthrough was green on 7bf1cf1; the two gate fixes after it (901aeb1) passed the quick check. **Not looked at in a browser yet (C-10):** the row menu, the state line, the upload dialog with the count line, the proxy card's new line; do it first on the dev VM (375 and 1440, light and dark) and send pictures to the coordinator.
**Open from the review:** G-4 (ask base about generic memories `HostMemory`/`SingleFlight`).

**Done with base 2.0.1-dev.9:** `IPersonDeleting` (V-3, `PersonSitesCleanup`), `PageResult.File` / `PageContext.File` (`SiteDownload` is gone, `SiteDownloadPage` replaces it), `ClientInfo.Host` (S-1, `UpdatePagesSettings`). **Base 2.0.1-dev.30:** `PostButton { NewTab }` and `FileDrop { FilesAndFolder, SendOnChoose }` are in; `PreviewButton` is gone and the site page has one upload box. Nothing waits for base any more for these two.

**No release while a stopgap is in the app** (owner, 2026-12-13): none remains (`PreviewButton` was removed with base dev.30). No owner approvals for builds; pictures of look changes go to the coordinator for him to see when he has time.

**Base findings** B-01 (switch title cut on a phone), B-03 (+ floats while scrolling), B-05, B-06 (update toast covers the first field) and P-14 are with the base chief.

**Only on the old PC, not needed:** a throwaway probe stack and headless browser profile in a temp folder (local test data only).

## How to start, test, publish

- Run: `docker compose up -d --build` (health check in the image). Tests: `scripts/test.sh` (throwaway PostgreSQL; without `BASE_TEST_DB` the database tests are skipped); `base/tools/check.sh` before a push; `scripts/check-app.sh --head` for drift. `PageBudgetTests` asks every fixed page with 10 000 sites; the walkthrough runs 240 views (375/820/1440, light and dark, with and without script).
- Release: GitHub Release from the release workflow on a tag; image `ghcr.io/juloc/pages:<version>`. Deploys are done with the owner's yes from `deploy/stack/docker-compose.yml`.
- Windows notes: builds and tests through the heavy-job wrapper; `.gitattributes` keeps LF (without it the base MANIFEST checks fail); `.gitignore` must not match `Data/` (case-insensitive, hid source folders once); the walkthrough needs a local Chrome.
- Commits as the owner's noreply identity (see the base rules); push and merge into `dev` freely, a release only with his yes (agent rules C-04).

## Known deviations and not verified

- No stopgap left (base 2.0.1-dev.30 brought `PostButton.NewTab` and the one-box `FileDrop`).
- `ListenPorts`: with `ASPNETCORE_URLS` set (developer tools) both ports bind to loopback; production unchanged (accepted).
- **Seen in the pictures, not fixed:** on a wide screen the round + button still floats over the content while scrolling (base 2.0.0, B-03); the meter at 1950 of 2000 files runs past the card's edge (base `Meter`). On `/settings` the Test and Save buttons of the proxy card stand in one row (a8ce90a): looked at 375 px and 1440 px, light and dark, with script; not without script; the key field sits close under the row.
- **Not checked:** the real file picker and folder upload; the sites port over real HTTPS behind the proxy (`ForwardedHeaders` deliberately not applied there, the host comes from the `Host` header as passed); the SQL of `PreviewStore` by a unit test (checked by running only); sign-in against a running hub and the app inside a real hub window; a registered service worker on the preview host (the browser pane refuses all workers); the quarantine folder in a running container; the states cert_pending, removing, busy, key refused, unreachable of the proxy client in a browser (tests only); the English texts and German text lengths in new dialogs on a phone.
- All drafts share one preview origin; accepted for 1.0 with one author (ARCHITECTURE.md). A site's `.svg`/`.html` runs script on its own origin (decision: a site is as trusted as its one author). The sites port limits only concurrent requests (64, then 503); a per-address limit is the proxy's job. `Cross-Origin-Resource-Policy: same-origin` blocks hotlinking, deliberately. Unicode paths compare byte for byte.
- Base issue, not ours: the base's session cookie loses `__Host-` without HTTPS.

## For the security review

Where each rule is tested is in the history file; the essentials:

- **Two ports:** `app.MapWhen(SiteServer.IsSitesRequest, ...)` runs **before** `UseBase()`, so 8081 never meets the base's pipeline and 8080 serves site files only through the app's own routes. Both ports are bound in code; any other port gives 404; 421 on the app port for the preview host and an existing site's host. Compose publishes both on `127.0.0.1` only.
- **Sites port (public):** host to site only for `<name>.<pages.domain>`, one label, state `published`; draft, unknown and foreign hosts give the same 404. Path through `SitePaths.Normalize` then `Resolve`, links never followed; a file is served only if in `site_files` and on disk. GET/HEAD only, no `Set-Cookie`. Strict headers and CSP on every answer; `external` widens only five source lists. Content type from the extension list; SVG answers are sandboxed. Own pool of 10 connections.
- **Preview host:** 256-bit link token, only its SHA-256 stored, 10 minutes, single use, GET only, turns into the `__Host-preview` cookie (the one cookie on the sites side); `no-store`, `noindex`, `Clear-Site-Data: "storage"` on redeem, no service workers.
- **App API:** every `/api/sites` route is `RequireRole("admin")` and scoped by the person in each statement; **no test asserts the role on every route** (read `SiteEndpoints.cs` in a review). Upload: 50 MB per file, 200 MB and 2000 files per site, temp dot-file then rename, booking in one transaction with a per-site lock. A file read back is always an attachment.
- **Data:** folder `<BASE_DATA>/sites/<guid>/`; start-up repair heals by hash, quarantines instead of deleting.
- A site's script cannot reach the app (probe 2026-11-25: every request failed, also on a page without a policy).
- The independent review of 2026-11-25 (findings 1 to 9, N1 to N11) is worked in; all are done, except: worker removal on the preview host not seen in a browser (finding 1), and N7, N8 untested or partly untested. The table is in the history file.

## Open questions for the owner

- The throwaway site `probe-<random>` (2026-12-01) is still published and its route live; the owner takes it back himself later (2026-12-15); chats do not sign in to the live app.
- The release and deploy of 1.0 (his yes).

Older history: [docs/history/STATE-until-2026-12-07.md](history/STATE-until-2026-12-07.md)
