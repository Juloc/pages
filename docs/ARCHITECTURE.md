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
Accounts, sessions, audit and settings come from the base. The domain suffix, the list of refused names and the proxy app's address and key are **settings**, not code. No `api_key` table in 1.0: the agent door will use the base's own doors (`BaseAppOptions.Doors`) and bring its table then.

**Names:** lowercase letters, digits, `-`; 1-40; not starting or ending with `-`; refused: the app's own label, `www`, the labels of the family's apps (setting), plus whatever the proxy's limits refuse.

## Files on disk

`/data/sites/<site-id>/<path>`. The id, not the name, is the folder, so a name change moves nothing. The database index is the truth for limits; the folder is the truth for content; a start-up check repairs differences (listed in the audit).

## Upload and path safety

- Normalise every path: split on `/`, refuse empty, `.`, `..`, absolute, backslash, NUL, control characters, a leading dot segment (**no dot-files**), names over 255 bytes or paths over 1024.
- Resolve to a full path and check it is still inside the site folder; refuse symlinks (never create them; archives are not unpacked in 1.0).
- The base's guard limits bodies to 64 KiB unless a path is listed exactly. `PUT /api/sites/{id}/files/{**path}` declares its own limit through the per-endpoint body limit (base 0.3.4); the guard is not worked around.
- Limits checked **before and while** writing (stream with a counter, stop at the limit, delete the partial file): 50 MB per file, 200 MB and 2000 files per site. A replaced file counts its difference.
- Write to a temp file in the same folder, then rename (a visitor never sees half a file); update `site_file` and the totals in one transaction.
- Content type is chosen **by extension from a fixed list** (html, css, js, json, txt, md, svg, png, jpg, gif, webp, avif, ico, woff2, pdf, mp3, mp4, webm, xml, webmanifest). Unknown extension: stored, served as `application/octet-stream` with `Content-Disposition: attachment`. Never sniffed from content.

## Serving (sites port)

1. Take `Host`, lower-case, strip port. Look up `site` where `host` matches and `state = 'published'`. Cached for a few seconds; invalidated on change.
2. Unknown or draft: one plain default page, status 404, same body for both (a draft's existence does not leak).
3. Path: normalise as above; `/` and any folder get `index.html`; no listing; no match is 404. Only GET and HEAD; ranges and `ETag` (from `sha256`) supported.
4. Headers on every response: `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Content-Security-Policy: default-src 'self' 'unsafe-inline' data:; frame-ancestors 'none'; form-action 'none'`. Per site a switch `external` (off by default, "may load from other servers": fonts, pictures, scripts from elsewhere) widens **only the source lists** (`https:` in the fetch directives) and keeps `frame-ancestors 'none'` and `form-action 'none'`. Next to the switch the app shows why a site with a font from elsewhere is broken without it, `Cross-Origin-Resource-Policy: same-origin`, `Permissions-Policy` empty, `Cache-Control: no-cache` with `ETag`. HSTS is the proxy's.
5. No cookie is ever set or read on this port. The app's session cookie is `__Host-` and scoped to the app's own host, so it is never sent to a site's host.
6. **Preview** lives on the **app port** at `/preview/<token>/…`, outside `/api`, **without the session cookie playing any part** (a sandboxed document has an opaque origin, so its sub-requests would not carry the `SameSite=Strict` cookie and would get 401; this is expected, to be **confirmed by running** in milestone 1 before relying on it). The signed-in administrator asks `POST /api/sites/{id}/preview` for a link; the app makes a random 256-bit token, stores only its hash, bound to the site, valid 10 minutes, renewable. Responses carry `Content-Security-Policy: sandbox allow-scripts`, `Cache-Control: no-store`, `Referrer-Policy: no-referrer` and the other headers. One single check for the whole prefix; no path under `/preview` answers without a valid token, and a token of site A never shows site B. The preview behaves differently from the live site for same-origin storage; the app says so in one line under the preview.

## App API (everything the interface does; agents can use it later)

All under `/api`, session or (later) API key, base's forgery checks, administrator only.

| Call | Does |
|---|---|
| `GET /api/sites` · `POST /api/sites` | list; create (name validated: lowercase letters, digits, `-`, 1–40; start template copied in) |
| `GET/PATCH/DELETE /api/sites/{id}` | read; rename (host changes, route re-asked if published); delete (unpublish first) |
| `GET /api/sites/{id}/files` | index |
| `GET/PUT/DELETE /api/sites/{id}/files/{**path}` | read, write (upload or editor save), delete |
| `POST /api/sites/{id}/move` | rename a file or folder |
| `POST /api/sites/{id}/preview` | preview link (token) |
| `PATCH /api/sites/{id}` also sets `external` | the switch |
| `POST /api/sites/{id}/publish` · `/unpublish` | state change plus the proxy request |
| `GET /api/sites/{id}/route` | route state and, when not automatic, the hand instruction |
| `GET /api/about` · `GET /api/health` | base contract |

## Proxy app (assumption, aligned with the proxy app's plan; paths confirmed by the orchestrator when that milestone is designed)

`pages` holds one bearer key (a setting, stored encrypted). It sends **only the host and whether the site is public or behind the proxy's sign-in**; it sends no upstream, because the proxy takes the address from the grant the owner made once.

- `POST …/routes {host, protected}` → `asked`; the proxy later reports a state.
- `GET …/routes/{host}` → `active | cert_pending | refused (+reason)`. `pages` polls while `asked` or `cert_pending` (background job, backoff) and on page open.
- `DELETE …/routes/{host}` on unpublish and delete.

The client sits behind **one small interface** so the paths change in one place. The proxy enforces its own limits; `pages` never decides what is allowed. If the proxy is unconfigured or away, publish still sets `published`, the route shows `none`, and the **hand instruction** (host, public or protected) is shown. Until the proxy supports this, the hand instruction is the way.

## Hub

Base's sign-in with the hub, silent when opened there; own form kept; role from the hub's statement maps to administrator or none. `/api/about` per the base contract. Opens inside the hub's window: no `frame-ancestors` block on the **app** port for the hub's origin (a setting); sites keep `frame-ancestors 'none'`.

## What is tested

Only security-critical and pure logic. **Split by port:** every app path (`/`, `/api/health`, `/api/sites`, `/base/…`, `/preview/…`) asked on the sites port gets the site answer (404 default page), never the app; no site content is reachable on the app port except through the preview. **Preview:** no path under `/preview` answers without a valid token; a token of site A never shows site B; expiry. **`external`** changes only the source lists of the policy. Also: path normalisation (traversal, dot-files, separators, long names, Unicode), limit accounting (replace, concurrent writes), content-type choice, host lookup (draft versus unknown give the same answer, port stripping, case), header set on every response kind, and that the sites port sends and accepts no cookie. Everything else by running it at phone width and wide, light and dark.

## Decisions (orchestrator, 2026-11-25)

1. Proxy interface as above. 2. One domain suffix as a setting in 1.0. 3. One process, two listeners. 4. The preview's different storage behaviour is accepted and shown in one line.

## Result of the sandbox experiment (2026-11-25, run in the Browser pane of the desktop app, Chromium; milestone 1d)

Question: what does a document with `Content-Security-Policy: sandbox allow-scripts` (opaque origin) do on the app's own origin? Tried with a throwaway route (not committed), signed in:

- Control, no sandbox: the page's script loaded and `fetch('/api/sites')` answered 200 (the session cookie is sent).
- **Sandboxed (any source list, also `*`): the page's `<script src>` from the same server was blocked** (`net::ERR_BLOCKED_BY_CLIENT`, also with `Cross-Origin-Resource-Policy: cross-origin` on the script), and an inline script that ran in the sandbox got **`TypeError: Failed to fetch` for every request to the app, `/api` and a plain route alike**.
- So the claim holds in a stronger form than expected: the cookie is not the only problem; a sandboxed preview on the app origin loads **none** of its own files (CSS, scripts, XHR) without CORS headers on every response. Which part is browser rule and which part the Browser pane's own blocking of `null` origins was not separated (no second browser tried).
- Also found: the base sets `X-Frame-Options: DENY`, `frame-ancestors 'none'`, a CSP of `script-src 'self'; style-src 'self'` (no inline style or script of a site) and `Cross-Origin-Resource-Policy: same-origin` on every answer. A preview of a site would have to overwrite all four per response (an endpoint can overwrite them; shown by the experiment), and a framed preview inside the app is not possible without `frame-ancestors 'self'`.

**Consequence:** the preview by token on the app port with `sandbox` is not a working design as written. Proposal (to be decided by the orchestrator): the preview is served by the **sites port** (the origin the live site has, a different origin from the app, same pipeline, same headers) under `/_preview/<token>/…`, token as designed (256-bit, hash stored, bound to the site, 10 minutes, renewable), opened by the app in a new tab. No sandbox needed because the site is on its own origin exactly as when live, so what the owner sees is what visitors get. Costs: it needs the sites port (milestone 2), so 1d moves behind it.
