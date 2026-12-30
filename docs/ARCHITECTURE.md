# Architecture (read by the orchestrator 2026-11-25, corrections worked in)

Scope: [SCOPE.md](SCOPE.md). No code yet. Where the proxy app's interface is unknown, this page states an **assumption**.

## Shape

One container plus PostgreSQL (the base's shape). One ASP.NET Core process with **two listeners**:

- **App port** (interface, API, preview): sessions, hub sign-in, setup. Not reachable from a site.
- **Sites port** (public): serves published sites by `Host` header. Knows nothing of sessions, cookies or the API; it only reads the `site` table and files.

Two ports so that a served site and the app never share an origin, a cookie jar or a route table. The proxy app routes site host names to the sites port and the app's own name to the app port.

**The split is the first thing in the pipeline and never depends on the `Host` header.** The process branches on the **local port of the connection** before any middleware of the base. The sites branch has its own tiny pipeline (lookup, headers, file) and nothing else is mapped there; the app branch never serves site content except through the preview.

**Decision (shared domain):** sites share a registrable domain with the app, the hub and the other apps of the family. A site's script can therefore send same-site requests to those hosts (the base's Origin and header checks refuse them; the base's cookie is `__Host-`, which a sibling host cannot overwrite) and can set cookies for the parent domain, which apps without `__Host-` cookies would see. So **in 1.0 a site is as trusted as the owner, who is the only author.** Anyone else publishing needs sites on a registrable domain of their own, or scripts forbidden (see IDEAS.md).

## Data (plain SQL, numbered migrations)

```sql
create table site (
  id          uuid primary key,
  name        text not null unique,      -- label, e.g. "blog": the subdomain
  -- no host column: the host is name + "." + the domain setting (computed)
  state       text not null default 'draft' check (state in ('draft','published')),
  external    boolean not null default false,  -- "may load from other servers"
  route_state text not null default 'none'
              check (route_state in ('none','asked','active','refused','cert_pending')),
  route_note  text,                      -- reason when refused
  bytes       bigint not null default 0,
  files       int    not null default 0,
  created_at  timestamptz not null default now(),
  updated_at  timestamptz not null default now()
);
create table site_file (                   -- index of the folder, for limits and listing
  site_id uuid references site(id) on delete cascade,
  path    text not null,                 -- normalised, relative, '/' separators
  bytes   bigint not null,
  type    text not null,                 -- content type from the fixed list
  sha256  bytea not null,
  primary key (site_id, path)
);
```
Accounts, sessions, audit and settings come from the base. The domain suffix, the preview host, the list of refused names and the proxy app's address and key are **settings**, not code. No `api_key` table in 1.0: the agent door will use the base's own doors (`BaseAppOptions.Doors`) and bring its table then.

**Names:** lowercase letters, digits, `-`; 1-40; not starting or ending with `-`; refused: the app's own label, `www`, the labels of the family's apps (setting), plus whatever the proxy's limits refuse.

## Files on disk

`/data/sites/<site-id>/<path>`. The id, not the name, is the folder, so a name change moves nothing. The database index is the truth for limits; the folder is the truth for content; a start-up check repairs differences (listed in the audit). A rename or move commits its booking first and moves the file after; a move the disk refuses puts the booking back. The start-up repair (`SiteRepair`) never deletes a file: a file the index does not know takes over a booking without a file that has the same SHA-256 (the two halves of a move a crash cut apart); every other unknown file, `.upload-*` leftover and folder of no site goes to `/data/sites-quarantine/<time>/<site-id>/<path>`, which is never served and never emptied by the app; index rows without a file are dropped.

## States of a site ("Stände", migration 005)

Every change of a site's files saves a **state**: the whole list `path -> SHA-256` after the change. `site_versions` (id, site, `seq` for the order, created, person, `via` = `page`, a tool name, `initial` or `outside`, counts added/changed/removed) and `site_version_files` (state, path, sha256, bytes); both go with the site (`on delete cascade`). A state holds no content: the content of a file that is replaced or removed is first copied to `/data/sites-versions/<xx>/<sha256>` (`SiteFolders.Versions`, beside the sites folder, never served), one copy per hash, written to a `.tmp-*` name and renamed (`SiteVersionStore.PreserveAsync`); a file that is unchanged is the live file. Invariant: every hash of every state is kept, or is the content of a live file; a live file is kept the moment it is replaced or removed.

- **One change = one state.** `SiteFileStore.ChangeAsync` runs a whole operation under the site's lock (a write, an upload, a replace, a move, a delete, a restore): the files before are read from the index, the work runs, and then the state is booked when the files differ. A replace or an upload of many files is one state. A work that fails midway still books a state of what it did change. A change that changes nothing books nothing (and a `replace_site_files` of the same files answers with no `id`).
- **First change of a site:** a site with no state first gets a state `initial` of its files as they were (the same when the last state is not what the files were: `outside`), so even the first change can be taken back.
- **Going back** (`SiteRestorer`): `undo_site_change(stateId)` makes the site the state BEFORE that state, and only while the site is still exactly as that state left it (else `site.changed_since`; a second undo of the same state is refused this way, it never flips). `restore_site_version(site, state)` makes the site exactly that state. Both check that every content is kept before they touch a file, delete first (no file/folder clash), then write; both are changes themselves and save a new state (so they can be undone), and keep what they replace.
- **Who:** every statement names the person through the site (`not_found` for another's state or site, as for a missing one). The ids are version-7 guids.
- **Retention** (`SiteVersionStore.PruneAsync`, after every booking and for every site at start): the newest 20 states of a site and every state younger than 30 days are kept; older ones go with the contents no state uses any more. A running change pins the contents it saved until its state is booked, and a clean-up takes turns with the saving (`Gate`), so a content a state is about to need is never removed. At start `SweepAsync` also removes contents no state uses that are older than an hour. `SiteStore.DeleteAsync` removes the contents the deleted site's states used (unless another state uses them).
- **Not yet:** the page (tab "Stände"), the line difference of a text file (the base has no text diff; `read_site_change` names the files only).

## Tools for an AI (the base's door)

Everything the person can do with their sites is a tool of the base's door (`POST /api/mcp/v1`, TOOL-01 to TOOL-06); a tool is the service a page uses, or a service of its own where the page's one does not fit. A tool acts as one person, and every statement names that person (another's site is `not_found`).

- **Reads:** `read_sites`, `read_site` (the site with its route and whether it has its own `404.html`), `read_site_files`, `read_site_text` (a text file of at most 200 KB, transient; the door cuts an answer over 32 000 characters and removes what looks like a secret), `read_site_versions`, `read_site_change`, `read_settings` (never the proxy key, only whether Caddy is connected).
- **Files (routine, `Undo = undo_site_change`, the answer's `id` is the state it saved):** `write_site_file` (one text file), `write_site_files` (several, text or base64; the others stay; checked whole before the first byte), `replace_site_files`, `move_site_file`, `undo_site_change`, `restore_site_version`. A freed tool runs unattended.
- **`delete_site_file` is dangerous** (always asks). The base allows no undo mark on a dangerous tool, so it has none; the state before is kept and `undo_site_change` or `restore_site_version` brings the files back.
- **Sites:** routine `create_site`, `rename_site` (the answer holds the name before), `unpublish_site`, `ask_route_again`, `create_preview_link`, `test_proxy`; dangerous `publish_site` (goes on the net), `set_site_external` (loosens the content policy), `update_pages_settings` (other addresses; a value left out stays, the answer holds the values before). The proxy's key and address stay with the person (`ChangeProxyKey`, `UpdateProxySettings` are no tools). What goes out (`GoesOut = true`, asks every time): `publish_site`, `set_site_external`, `update_pages_settings`, `delete_site_file`, `rename_site`, `ask_route_again`, `create_preview_link`; the writes of files keep their undo and can be freed.
- **`delete_site` is dangerous** and takes a site to the bin: off the net at once (draft, route queued for removal, previews gone), `sites.deleted_at` set (migration 006), files and states kept. Every read of a site says `deleted_at is null`, so a site in the bin is found by no list, page, tool, preview or public address, and its name is free (the unique index covers only sites not in the bin). `RestoreSite` (TOOL-06, no tool) brings it back as a draft; after 30 days `SiteBinWorker` deletes it for good with folder, states and contents. No step-up: the page asks a short question.
- **Main tools** (what `tools/list` shows by default): `read_sites`, `read_site`, `read_site_files`, `create_site`, `write_site_file`, `replace_site_files`, `publish_site`, `undo_site_change`.
- **Not a tool:** the fallback-index switch of a site, uploads and downloads of the page.

## Upload and path safety

- Normalise every path: split on `/`, refuse empty, `.`, `..`, absolute, backslash, NUL, control characters, a leading dot segment (**no dot-files**), names over 255 bytes or paths over 1024.
- Resolve to a full path and check it is still inside the site folder; refuse a path whose file or any parent inside the site folder is a link (never create links; archives are not unpacked in 1.0). **Built (`SitePaths.ResolveReal`).**
- The base's guard limits bodies to 64 KiB unless a path is listed exactly. `PUT /api/sites/{id}/files/{**path}` declares its own limit through the per-endpoint body limit (base 0.3.4); the guard is not worked around.
- Limits checked **before and while** writing (stream with a counter, stop at the limit, delete the partial file): 50 MB per file, 200 MB and 2000 files per site. A replaced file counts its difference.
- Write to a temp file in the same folder, then rename (a visitor never sees half a file); update `site_file` and the totals in one transaction.
- Content type is chosen **by extension from a fixed list** (html, css, js, json, txt, md, svg, png, jpg, gif, webp, avif, ico, woff2, pdf, mp3, mp4, webm, xml, webmanifest). Unknown extension: stored, served as `application/octet-stream` with `Content-Disposition: attachment`. Never sniffed from content.

## Serving (sites port)

1. Take `Host`, lower-case. The port is stripped before comparing, in the request and in the settings (so a setting such as `localhost:8081` still works for trying on one machine). Look up `site` where `host` matches and `state = 'published'`. Cached for a few seconds; invalidated on change.
2. Unknown or draft: one plain default page, status 404, same body for both (a draft's existence does not leak).
3. Path: normalise as above; `/` and any folder get `index.html`; no listing; no match is 404, unless the site's switch `fallback_index` is on (default off): then an unknown path (not under `/_kit/`, valid by the rules above) answers 200 with the root `index.html`, and 404 when that is missing. An unknown address of a found site (published or previewed) answers **404 with the site's own `404.html`** from its top folder, when it has one and a page is asked for (`Accept` names `text/html`; or takes anything and the address has no extension or ends in `.html`/`.htm`), with the headers of any of its files and without `ETag` or ranges; else the default page of point 2. `/404.html` itself is an ordinary file. Only GET and HEAD; ranges and `ETag` (from `sha256`) supported.
4. Headers on every response: `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Content-Security-Policy: default-src 'self' 'unsafe-inline' data:; frame-ancestors 'none'; form-action 'none'`. Per site a switch `external` (off by default, "may load from other servers": fonts, pictures, scripts from elsewhere) widens **only the source lists** (`https:` in the fetch directives) and keeps `frame-ancestors 'none'` and `form-action 'none'`. Next to the switch the app shows why a site with a font from elsewhere is broken without it, `Cross-Origin-Resource-Policy: same-origin`, `Permissions-Policy` empty, `Cache-Control: no-cache` with `ETag`. HSTS is the proxy's.
5. No cookie is ever set or read on this port, **with one exception: the preview host** (below). A site's own host never looks at a cookie or at `/_preview`. The app's session cookie is `__Host-` and scoped to the app's own host, so it is never sent to a site's host.
6. **Preview (decided by the orchestrator 2026-11-25, after the experiment at the end of this page; built after the sites port, milestone 2).** It lives on the **sites port, on a host of its own, at the root**, not under a path prefix (a site with root-absolute links such as `/style.css` would break under `/_preview/<token>/…`, and a preview under a published site's host would share that site's origin).
   - One **setting, the preview host** (for example `preview.<suffix>`), routed to the sites port like a site. Without it there is no preview and the app says so in one line.
   - The signed-in administrator asks `POST /api/sites/{id}/preview` for a link: a random 256-bit token (hash stored, bound to the site, valid 10 minutes). The link is `https://<preview host>/_preview/<token>`.
   - That request, **and only on the preview host**, sets a host-only cookie `__Host-preview` (`HttpOnly`, `Secure`, `SameSite=Lax`, 10 minutes) and redirects to `/`. From then on the preview host serves that draft at the root, chosen by the cookie; one preview at a time per browser.
   - Everything else as on the sites port: the same headers and content policy as the live site (so the preview behaves like the live site), plus `Cache-Control: no-store` and `X-Robots-Tag: noindex`. Without a valid cookie the preview host answers the default 404. The preview host never serves a published site's files by its own name.
   - **The one exception** to "the sites port never sets or reads a cookie": the preview needs a state that follows relative and root-absolute links, and the token in the URL cannot. Reason it is acceptable: the cookie is host-only on a host that serves nothing but previews, it grants read of one draft of the owner's own site for 10 minutes, and no other host looks at it.
   - Storage behaviour matches the live site (own origin), so the earlier one-line warning about different behaviour is not needed.

## App API (everything the interface does; agents can use it later)

All under `/api`, session or (later) API key, base's forgery checks, administrator only.

| Call | Does |
|---|---|
| `GET /api/sites` · `POST /api/sites` | list; create (name validated: lowercase letters, digits, `-`, 1–40; start template copied in) |
| `GET/PATCH/DELETE /api/sites/{id}` | read; rename (host changes, route re-asked if published); delete (unpublish first) |
| `GET /api/sites/{id}/files` | index |
| `GET/PUT/DELETE /api/sites/{id}/files/{**path}` | read, write (upload or editor save), delete |
| `POST /api/sites/{id}/move` | rename a file or folder |
| `POST /api/sites/{id}/preview` | preview link (token); answers that there is no preview when the preview host setting is empty |
| `PATCH /api/sites/{id}` also sets `external` | the switch |
| `POST /api/sites/{id}/publish` · `/unpublish` | state change plus the proxy request |
| `GET /api/sites/{id}/route` | route state and, when not automatic, the hand instruction |
| `GET /api/about` · `GET /api/health` | base contract |

## Proxy app (the contract of `caddy`, section 11 of its ARCHITECTURE.md; milestone 3 of `pages`)

Read from the proxy app's text (read only); the open points were settled with the proxy app's chat on 2026-11-25 (below). Nothing is built on either side yet; `pages` builds its client against a stand-in it writes itself. **The contract is the proxy app's; this section says how `pages` uses it.**

### The door and the key

- One door, `{proxy address}/api/apps/v1`, a bearer key per app: `Authorization: Bearer <key>`, the key looks like `cdy_<id>_<secret>`, is shown once to the owner in the proxy app and is pasted into the settings of `pages`. No session, no `X-Base`, no Origin (the proxy's door never reads cookies).
- **Where `pages` keeps it:** two instance settings outside the generic rules, like the hub's secret (the base's pattern in `HubSettingsStore`): `pages.proxy.url` (https; plain http only for this machine) and `pages.proxy.key` (encrypted with the base's `SecretBox` under an owner id of its own, never sent to a browser, never in a log or an answer; the card shows only "key set" and the id part). Switch `pages.proxy.enabled`. Without all three the client does nothing, publishing works as now and the hand instruction shows (CODE-01: the app works alone).
- Rotating the key is pasting a new one. A `401` stops the client (below).

### Calls (what the stand-in has to speak)

| Call | Used for |
|---|---|
| `PUT /routes/{host}` body `{"protected": bool}` | publish (and "ask again"); idempotent by host; changed `protected` is a change |
| `GET /routes` | the poll: every route this app holds, with state, in **one** request per cycle; the poll only ("Test connection" is `GET /grant`) |
| `GET /routes/{host}` | planned (one host, after a change, for the page of that site); **not used**: the client has no call for it |
| `GET /grant` (`/api/apps/v1/grant`) | the public part of the grant: domains, name patterns, allowed modes, maximum, routes in use; used for "Test connection" (a `401` tells a wrong key), for "2 of 5 routes" in the settings card, and to **pre-check a name** before publishing |
| `DELETE /routes/{host}` | unpublish, rename (the old host), delete a site; idempotent (`204` also when gone) |

The answer: `{host, protected, state, reason?, since, certificate: {state, notAfter}}`. Status: `200`, `201` first ask, `202` removal pending, `204` after delete, `400`, `401`, `404` (not this app's host: for `pages` the same as "gone"), `429` with `Retry-After`. **A refusal is a `200` with `state: refused`**, not an error.

The client is one small interface (`IProxyClient`: `PutAsync`, `ListAsync`, `GetAsync`, `DeleteAsync`, returning a typed answer or one of `Unauthorized`, `RateLimited(retryAfter)`, `Unreachable`, `Invalid`), so the paths live in one class and the stand-in is a second class.

### What `pages` stores for a site

New columns on `sites` (a migration in milestone 3): `protected boolean` (public or behind the proxy's sign-in; chosen at publish, default public), `route_state` gets `removing`, `route_note` holds the reason code, `route_since`, `route_checked_at`, `route_want text` (`none | present | absent`: what the owner wants), and a table `route_removals(host, since)` for hosts that must be deleted at the proxy but whose site is already gone (delete of a site, rename). Hosts the proxy lists that `pages` does not know are **not touched** (another app's or the owner's; and `GET /routes` returns only this app's anyway).

### The reconciler (one background job)

It brings `route_want` and the proxy's state together, idempotently, so a crash or a pause loses nothing:
1. `publish` sets `state = published`, `route_want = present`, `route_state = asked` (if the client is configured) and wakes the job. `unpublish` sets `state = draft` **at once** (the site stops answering here whatever the proxy does) and `route_want = absent`. Rename of a published site: a `route_removals` row for the old host and a new ask. Delete: a `route_removals` row for a published site.
2. The job sends `PUT` for `present` sites whose route is not yet `asked` at the proxy, `DELETE` for `absent` sites and for `route_removals`, and polls `GET /routes` while any site is `asked`, `cert_pending` or `removing`.
3. **It never asks again after a `refused`** (the proxy: "the app must not retry without changing something"); that includes `removed_by_owner`, so the owner's deletion in the proxy is not fought. The owner presses "Ask again" (or changes the site) to ask once more.

### How often it asks

- While something is `asked`, `cert_pending` or `removing`: one `GET /routes` every **5 s for the first minute**, then every **30 s** for ten minutes, then every **2 min** (and stops after an hour with a visible "waiting for the proxy" note; opening the site's page or pressing "Check now" asks once more). With nothing waiting: one `GET /routes` every 10 minutes and at start (finds a route the owner removed or a refused grant), to keep the chips true.
- Limits: 30 requests and 10 changes per minute per key. The job keeps a budget of **20 requests and 8 changes per minute**, one request in flight, and paces a backlog (after a long pause) instead of bursting.
- **On `429`:** the whole client waits for `Retry-After` (at least 1 s, capped at 5 minutes), no state is changed, the page shows "the proxy is busy, trying again at <time>". Changes are queued in the database (`route_want`), not in memory.
- **On `401`:** the client stops calling until the key or the address is changed in the settings; the settings card and the site pages show "the proxy refused the key"; nothing about the sites changes.
- **On `Unreachable` (network, 5xx):** keep the last known state, show "the proxy cannot be reached" with the time of the last good answer, retry with backoff (10 s, 30 s, 1 min, 5 min, then every 5 min). **Publishing never fails because the proxy is away**; the hand instruction stays available.
- **On `400`:** a bug of `pages` (the host or the body); logged as such, the site shows "the proxy did not accept this host" and the reconciler does not retry.

### What the page shows (chip and one line, German and English, all through `t()`)

The publishing card starts with one state line: "Entwurf, nur du siehst sie." or "Online unter <address>" (a link). The chip and line below show only when the proxy app is set up and the route of a published site is not active, or a removal is still waiting (owner's choice, 2026-12-13); without the proxy app the hand instruction sits in a closed fold. The site list shows one badge: Entwurf, Online, Online, Route kommt (asked, cert_pending) or Online, Route fehlt (none, refused, removing; only with the proxy app).

| State | Chip | Line |
|---|---|---|
| `none` (no client, or draft) | No route | published without the proxy app: the hand instruction, in a closed fold |
| `asked` | Route asked | waiting for the proxy to apply it |
| `cert_pending` | Certificate pending | the route is live, the certificate is not there yet |
| `active` | (nothing shown) | the state line says "Online unter <address>" |
| `removing` | Route being removed | |
| `refused` | Route refused | the reason, from the table below, and "Ask again" |
| (client trouble) | Proxy busy / key refused / not reachable | as above; the last known state stays visible |

| Reason code | Text for the owner | What can be done |
|---|---|---|
| `not_in_grant` | The proxy's grant does not list this domain. | change `pages.domain` or the grant |
| `name_not_allowed` | The name does not fit the patterns of the grant. | rename the site |
| `invalid_host` | The host name is not valid. | rename the site |
| `name_unavailable` (also the older `host_taken`, `name_taken`, `name_reserved`) | This name is not free at the proxy, choose another. | rename the site |
| `mode_not_allowed` | The grant does not allow public (or protected) routes. | change the choice or the grant |
| `limit_reached` | The grant allows no more routes. | take another site back or raise the grant |
| `grant_disabled`, `domain_disabled` | The owner switched this off in the proxy. | the owner, in the proxy |
| `removed_by_owner` | The route was removed in the proxy. | "Ask again" |
| `apply_failed` | The proxy could not apply it (details only in the proxy). | try again later |
| `blocked_by_drift` | (stays `asked`) The proxy waits for its owner, who sees a banner. | wait; the note says so after a minute |

### The preview host is a route too

*(Superseded 2026-11-27: the preview host is a route by hand, see "As built at the proxy app".)* The preview host (`preview.<domain>`) points at the same sites port and needs a route like a site: `pages` asks for it with the same `PUT`, **public**, an ordinary ask whose exact label the owner puts into the grant's list of patterns; it counts towards the maximum. It is asked **public** (the token and the short cookie are its protection; a sign-in of the proxy in front would be a second login for the owner). It is not a site, so it has no row in `sites`: its state is kept in the settings (`pages.previewRoute`: state, note, checked-at) and shown in the settings card. It is asked when the preview host setting is saved and the client is on.

### What was settled with the proxy app (2026-11-25)

- A grant holds a **list** of name patterns (an exact label, or a label with at most one `*`). A bare `*` is possible when the owner ticks it knowingly. The proxy still refuses a name that already has a route or is on the owner's reserved list (`name_taken`, `name_reserved`), so `pages` needs no prefix in its site names.
- The proxy passes the visitor's original `Host` to the sites port, always.
- A host with a port is never asked for (the client refuses it). No automatic re-ask after `refused` or `removed_by_owner`; "Ask again" is the owner's button. Rename is `DELETE` plus `PUT`, paced.
- `GET /api/apps/v1/grant` returns the public part of the grant; `pages` plans with it: "Test connection", "2 of 5 routes", and a name pre-check against the patterns and the number in use (the pre-check only warns; the proxy's answer decides).
- `blocked_by_drift` comes with the state `asked`: the page says "waiting for the proxy's owner" and active polling stops after an hour.

### As built at the proxy app (2026-11-27)

- One code for every name that is not free (the owner's, another app's, under a wildcard route of the owner, reserved): `name_unavailable`, so a key cannot probe the owner's host names.
- Patterns never contain a dot; a grant has domains and **one** list of patterns. pages' grant: the family domain only, pattern "any free name", target the sites port, public, a maximum number of routes. **The preview host stays a route made by hand** (it is below the app's own name, not a label of the family domain), so pages does not ask for it.
- For a name pages does not hold yet, `limit_reached` (maximum, new names per day, changes per day) comes **before** `name_unavailable`: with a full quota pages cannot tell whether a name is free, and says "the proxy allows no more routes today or in total".
- `DELETE` answers **202** with state `removing`, also for a host that was never live; it disappears afterwards (`GET` 404); a second `DELETE` of a gone host is 204. pages treats 202 and 204 alike and polls until 404.
- A daily limit per grant (`changes_per_day`, 100 by default) counts new names, changes of `protected` and deletions. Over it a `PUT` is `200 refused / limit_reached`, a `DELETE` is `429` with `Retry-After: 3600`; pages keeps the removal queued and tries after that time.
- Address: the proxy app joins the shared external Docker network with a fixed alias; pages' `deploy/stack` joins the same network with its app service only and uses `http://<alias>:8080/api/apps/v1` as the setting.

### Not touched by this contract (stays by hand)

The route of the app itself (`pages.<domain>` to port 8080) is made by the owner in the proxy; the grant's upstream is the sites port only. The proxy must pass the visitor's original `Host` to the sites port (see Forwarded headers).

### Tests (milestone 3)

Against the stand-in: the paths and bodies as listed (also `GET /grant`: the pre-check of a name, the count in the card); idempotent repeats; every state and every reason code is mapped to a chip and a text; no re-ask after `refused` (also `removed_by_owner`); `429` stops everything for `Retry-After` and loses no change; `401` stops the client; unreachable keeps the last state; unpublish is draft at once; rename and delete leave a removal that is retried until `204`; a host the proxy lists that is not ours is not touched; the key is never in an answer or a log line and the stored value is encrypted; budget per minute is held with a backlog. The client class itself is tested against the stand-in over real HTTP.

## Hub

Base's sign-in with the hub, silent when opened there; own form kept; role from the hub's statement maps to administrator or none. `/api/about` per the base contract. Opens inside the hub's window: no `frame-ancestors` block on the **app** port for the hub's origin (a setting); sites keep `frame-ancestors 'none'`.

## What is tested

Only security-critical and pure logic. **Split by port:** every app path (`/`, `/api/health`, `/api/sites`, `/base/…`, `/preview/…`) asked on the sites port gets the site answer (404 default page), never the app; no site content is reachable on the app port (the preview is on the sites port). **Preview:** no path on the preview host answers without a valid cookie; a token is single-purpose (site A never shows site B); the cookie is ignored on every other host and `/_preview` is just a 404 on them; an expired token and an expired cookie are refused. **`external`** changes only the source lists of the policy. Also: path normalisation (traversal, dot-files, separators, long names, Unicode), limit accounting (replace, concurrent writes), content-type choice, host lookup (draft versus unknown give the same answer, port stripping, case), header set on every response kind, and that the sites port sends and accepts no cookie. Everything else by running it at phone width and wide, light and dark.

## As built (milestone 2)

- The sites branch is `app.MapWhen` on `Connection.LocalPort == 8081`, before `UseBase`; it builds its own headers and does not use the base's. The file index is asked per request (one row), the site by host from a 5 second cache.
- Settings are `pages.domain` and `pages.previewHost` (a port may follow, so `localhost:8081` works for trying on one machine); the host name of a site is computed, not stored.
- Preview tokens live in the table `previews` (`link` once, `session` for the cookie).
- After the review: both ports are bound in code; the app port refuses (421) the hosts of sites and of the preview; the sites port has its own pool (10) and a limit of 64 requests at once; the start-up repair exists (`SiteRepair`); the proxy client came with milestone 3 (below).

## As built (milestone 3, version 0.2.0)

The client of the proxy app is in `src/Pages/Integrations/Proxy` (the HTTP client), `src/Pages/Logic/Proxy` (settings, route store, engine, pacing), `src/Pages/Data/Proxy` (the answers) and `src/Pages/Workers` (`RouteJob`); the services are in `src/Pages/Service/Settings` (`ReadProxySettings`, `UpdateProxySettings`, `ChangeProxyKey`, `TestProxy`) and `src/Pages/Service/Sites` (`ReadRoute`, `AskRoute`, `CheckRoute`). Where it differs from the plan above (section 11 of the proxy app's text wins):
- **Public only.** The grant is public, so there is no `protected` column and the body is always `{"protected":false}`; the preview host is not asked for (a route by hand).
- **Columns:** `route_want`, `route_since` (null = no answer yet; a site taken back with it null still gets a DELETE, as the PUT may have reached the proxy), `route_checked_at`, and one more, `route_cert_until`; `route_state` also takes `removing`; table `route_removals(host, since, retry_after)` (migration 003). A row is removed as soon as the proxy accepted the delete (202, 204 or 404); polling to 404 is only done for sites.
- **Settings** `pages.proxy.url`, `pages.proxy.key` (SecretBox, own owner id), `pages.proxy.enabled`; the card on the page `/settings` (forms posting `do=proxy`, `do=key`, `do=test`). A wrong key on "Test" answers 409 `proxy.key_refused`, not 401 (the browser would read 401 as a lost session). A successful test clears "key refused".
- **Engine** (`RouteEngine`, pure of time and database through `IRouteStore` and a `TimeProvider`): one step does at most one request and returns the wait; changes first (removals, deletes of taken-back sites, asks), then the poll. The poll applies `GET /routes` to every site with a wish. A site that was asked and is missing from the list becomes `refused / removed_by_owner`, except one that is already refused (the list need not hold refused hosts). A host with a port, or a missing domain, is never sent. 429 on a change that is not a delete pauses the whole client; a 429 on DELETE only pauses deletes (up to the given time, an hour for the daily limit) and is also stored in `route_removals.retry_after`.
- `RouteSignal` wakes the job (publish, take back, rename, delete, settings, "Ask again", "Check now").
- **Pages:** `ReadRoute` gives, besides the state, `automatic`, `want`, `reason`, `since`, `checkedAt`, `certificateUntil`, `trouble` (`busy`, `key`, `unreachable`), `busyUntil`, `lastGood`, `pollStopped`, and the part `/sites/{id}/route` (`SiteRoutePart`) draws it; "Ask again" and "Check now" are the services `AskRoute` and `CheckRoute`, posted from the site page. The site page looks again every 5 s while something waits.
- **Not done:** a changed domain setting does not move the routes of published sites; the pre-check of a name against the grant's patterns (the proxy's answer decides); the "n of max" is shown only in the settings card.

## Forwarded headers on the sites port

The sites branch runs before the base's pipeline, so `UseForwardedHeaders` never applies to it: the host is the `Host` header of the connection. **The proxy in front must pass the original `Host` of the visitor** (Caddy does by default); `X-Forwarded-Host`, `Forwarded` and `X-Forwarded-Proto` are ignored on that port. If the proxy rewrites `Host` (for example to the upstream's address) every site answers 404, which is safe and visible. The preview link's scheme is taken from the app port, where the base's forwarded-proto handling applies for a trusted proxy. The app port answers 421 for the preview host and for the host of any existing site, so a mistaken route that points a site name at the app port is refused, not served.

## Decisions (orchestrator, 2026-11-25)

1. Proxy interface as above. 2. One domain suffix as a setting in 1.0. 3. One process, two listeners. 4. Preview: on the sites port, on a preview host, cookie-based, as in item 6 of Serving (replaces the first design, a token path with sandbox on the app port).

## Result of the sandbox experiment (2026-11-25, run in the Browser pane of the desktop app, Chromium; milestone 1d)

Question: what does a document with `Content-Security-Policy: sandbox allow-scripts` (opaque origin) do on the app's own origin? Tried with a throwaway route (not committed), signed in:

- Control, no sandbox: the page's script loaded and `fetch('/api/sites')` answered 200 (the session cookie is sent).
- **Sandboxed (any source list, also `*`): the page's `<script src>` from the same server was blocked** (`net::ERR_BLOCKED_BY_CLIENT`, also with `Cross-Origin-Resource-Policy: cross-origin` on the script), and an inline script that ran in the sandbox got **`TypeError: Failed to fetch` for every request to the app, `/api` and a plain route alike**.
- So the claim holds in a stronger form than expected: the cookie is not the only problem; a sandboxed preview on the app origin loads **none** of its own files (CSS, scripts, XHR) without CORS headers on every response. Which part is browser rule and which part the Browser pane's own blocking of `null` origins was not separated (no second browser tried).
- Also found: the base sets `X-Frame-Options: DENY`, `frame-ancestors 'none'`, a CSP of `script-src 'self'; style-src 'self'` (no inline style or script of a site) and `Cross-Origin-Resource-Policy: same-origin` on every answer. A preview of a site would have to overwrite all four per response (an endpoint can overwrite them; shown by the experiment), and a framed preview inside the app is not possible without `frame-ancestors 'self'`.

**Consequence:** the preview by token on the app port with `sandbox` is not a working design as written. The orchestrator decided (2026-11-25) on a preview host on the sites port at the root with a short cookie, see Serving item 6. The first proposal, kept for the record: the preview is served by the **sites port** (the origin the live site has, a different origin from the app, same pipeline, same headers) under `/_preview/<token>/…`, token as designed (256-bit, hash stored, bound to the site, 10 minutes, renewable), opened by the app in a new tab. No sandbox needed because the site is on its own origin exactly as when live, so what the owner sees is what visitors get. Costs: it needs the sites port (milestone 2), so 1d moves behind it.

## Accepted for 1.0 after the review (2026-11-25)

- **One preview origin for all drafts.** A script in draft A can, within the ten minutes of its cookie, reach what the preview host shows afterwards, and a tab of A left open can read the preview of draft B once the cookie points to B (a service worker is closed by `worker-src 'none'` and `Clear-Site-Data`, the open tab is not). Between two drafts of the same owner this is accepted: the owner is the only author. **Precondition for anyone else publishing:** a preview origin per site (and, as already written, a registrable domain of its own for sites, or no scripts).
