# Architecture (draft for the orchestrator's review)

Scope: [SCOPE.md](SCOPE.md). No code yet. Where the proxy app's interface is unknown, this page states an **assumption**.

## Shape

One container plus PostgreSQL (the base's shape). One ASP.NET Core process with **two listeners**:

- **App port** (interface, API, preview): sessions, hub sign-in, setup. Not reachable from a site.
- **Sites port** (public): serves published sites by `Host` header. Knows nothing of sessions, cookies or the API; it only reads the `site` table and files.

Two ports so that a served site and the app never share an origin, a cookie jar or a route table. The proxy app routes site host names to the sites port and the app's own name to the app port.

## Data (plain SQL, numbered migrations)

```sql
create table site (
  id          uuid primary key,
  name        text not null unique,      -- label, e.g. "blog": the subdomain
  host        text not null unique,      -- full host, e.g. blog.example.com
  state       text not null default 'draft' check (state in ('draft','published')),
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
create table api_key (                     -- unused in 1.0; keeps the agent door open
  id uuid primary key, name text not null, hash bytea not null, created_at timestamptz not null default now());
```
Accounts, sessions, audit and settings come from the base. The domain suffix and the proxy app's address and key are **settings**, not code.

## Files on disk

`/data/sites/<site-id>/<path>`. The id, not the name, is the folder, so a name change moves nothing. The database index is the truth for limits; the folder is the truth for content; a start-up check repairs differences (listed in the audit).

## Upload and path safety

- Normalise every path: split on `/`, refuse empty, `.`, `..`, absolute, backslash, NUL, control characters, a leading dot segment (**no dot-files**), names over 255 bytes or paths over 1024.
- Resolve to a full path and check it is still inside the site folder; refuse symlinks (never create them; archives are not unpacked in 1.0).
- Limits checked **before and while** writing (stream with a counter, stop at the limit, delete the partial file): 50 MB per file, 200 MB and 2000 files per site. A replaced file counts its difference.
- Write to a temp file in the same folder, then rename (a visitor never sees half a file); update `site_file` and the totals in one transaction.
- Content type is chosen **by extension from a fixed list** (html, css, js, json, txt, md, svg, png, jpg, gif, webp, avif, ico, woff2, pdf, mp3, mp4, webm, xml, webmanifest). Unknown extension: stored, served as `application/octet-stream` with `Content-Disposition: attachment`. Never sniffed from content.

## Serving (sites port)

1. Take `Host`, lower-case, strip port. Look up `site` where `host` matches and `state = 'published'`. Cached for a few seconds; invalidated on change.
2. Unknown or draft: one plain default page, status 404, same body for both (a draft's existence does not leak).
3. Path: normalise as above; `/` and any folder get `index.html`; no listing; no match is 404. Only GET and HEAD; ranges and `ETag` (from `sha256`) supported.
4. Headers on every response: `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Content-Security-Policy: default-src 'self' 'unsafe-inline' data:; frame-ancestors 'none'; form-action 'none'` (a site may need inline style; it cannot reach outward by script to the app, which is another origin anyway), `Cross-Origin-Resource-Policy: same-origin`, `Permissions-Policy` empty, `Cache-Control: no-cache` with `ETag`. HSTS is the proxy's.
5. No cookie is ever set or read on this port. The app's session cookie is `__Host-` and scoped to the app's own host, so it is never sent to a site's host.
6. **Preview** is served by the **app port** under `/preview/<site-id>/…`, signed in only, with `Content-Security-Policy: sandbox allow-scripts` (an opaque origin, so previewed scripts cannot call the app's API) and the same other headers. This is the one place a draft is visible.

## App API (everything the interface does; agents can use it later)

All under `/api`, session or (later) API key, base's forgery checks, administrator only.

| Call | Does |
|---|---|
| `GET /api/sites` · `POST /api/sites` | list; create (name validated: lowercase letters, digits, `-`, 1–40; start template copied in) |
| `GET/PATCH/DELETE /api/sites/{id}` | read; rename (host changes, route re-asked if published); delete (unpublish first) |
| `GET /api/sites/{id}/files` | index |
| `GET/PUT/DELETE /api/sites/{id}/files/{path}` | read, write (upload or editor save), delete |
| `POST /api/sites/{id}/move` | rename a file or folder |
| `POST /api/sites/{id}/publish` · `/unpublish` | state change plus the proxy request |
| `GET /api/sites/{id}/route` | route state and, when not automatic, the hand instruction |
| `GET /api/about` · `GET /api/health` | base contract |

## Proxy app (assumption)

Matches `caddy` milestone 7: `pages` holds **one key** for the proxy app (a setting, stored encrypted). Calls, all idempotent by host:

- `POST /routes {host, upstream: <sites port address>}` → `asked`; proxy replies with a state it later updates.
- `GET /routes/{host}` → `active | cert_pending | refused (+reason)`. `pages` polls while `asked` or `cert_pending` (background job, backoff) and on page open.
- `DELETE /routes/{host}` on unpublish and on delete.

The proxy enforces its own limits (domain, name pattern, own address only); `pages` never decides what is allowed. If the proxy is not configured or unreachable, publish still sets `published` and the route shows `none` with the **hand instruction** (host, upstream). Publishing never fails because the proxy is away. Shape to be confirmed against `caddy`'s design when it exists.

## Hub

Base's sign-in with the hub, silent when opened there; own form kept; role from the hub's statement maps to administrator or none. `/api/about` per the base contract. Opens inside the hub's window: no `frame-ancestors` block on the **app** port for the hub's origin (a setting); sites keep `frame-ancestors 'none'`.

## What is tested

Only security-critical and pure logic: path normalisation (traversal, dot-files, separators, long names, Unicode), limit accounting (replace, concurrent writes), content-type choice, host lookup (draft versus unknown give the same answer, port stripping, case), header set on every response kind, and that the sites port sends and accepts no cookie. Everything else by running it at phone width and wide, light and dark.

## Open points for the orchestrator

1. Proxy interface above is an assumption; `caddy` should confirm or correct.
2. Subdomain suffix as a setting: one domain in 1.0.
3. Two listeners in one process versus two processes: chosen one process (simple); revisit if the load budget needs it.
4. Preview via `sandbox` CSP means sites that need same-origin storage behave differently in preview than live; accepted.
