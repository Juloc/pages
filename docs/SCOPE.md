# Scope: what we build now

Status: **agreed**, 2026-11-24 (the owner confirmed the orchestrator's plan on 2026-11-25 after it differed from his first answers here; the plan below is the one that counts). Changes only with his yes. New ideas go into [IDEAS.md](IDEAS.md).

## Goal

From the phone or the desktop, opened through the hub with its one sign-in: I give a site a name, put files into it (upload or a small editor), see a preview, and publish it. It is then reachable under its own host name with a valid certificate, without touching the proxy by hand. A site is a small static website: a name plus a folder of files.

`pages` is a project of its own, not a feature of the proxy app. It works alone on its own port; the hub adds the sign-in, the proxy app adds route and certificate.

## Facts from the neighbouring plans

- **Proxy app (`caddy`):** the automatic route is its milestone 7 (version 1.1, after its switch). Until then `pages` shows which route to add by hand. The old mini-site needs a home before that switch.
- **Its frame for such a request:** which domain, which name pattern, only to the app's own address, public or protected; each app has its own key. "Refused" is a normal state in `pages`.
- **Family base:** one sign-in through the hub (OpenID Connect) creates the app's own session; roles; `/api/about`; the app keeps its own sign-in form too.

## Version 1.0: milestones (one open at a time, each ends in something to open)

| # | Milestone | Done when |
|---|---|---|
| 1 | **Sites and files** | List of sites; create, rename, delete; upload files and folders; rename and delete files; a small text editor; a preview (signed in only); limits enforced. A new site starts from the one start template. |
| 2 | **Serving** | One port, site chosen by host name; safe headers and content types; no directory listing; a default page for unknown names; "draft" versus "published" works (a draft is not reachable by name). |
| 3 | **The proxy app** | "Publish" asks the proxy app for route and certificate; state shown (asked, active, refused, certificate pending); "unpublish" removes the route. Until the proxy app can: a clear instruction which route to add by hand. |
| 4 | **The hub** | Sign-in through the hub next to the app's own account, `/api/about`, opens inside the hub's window. |

## After 1.0: the site kit and the AI builder (planned 2026-11-27)

Planned with the owner in detail in [AI-SITES.md](AI-SITES.md). In short: **1.1** a site kit of pages' own (four themes, components, start templates), **1.2** "Mit KI erstellen" in pages through the JulOS AI gateway (proposals the owner previews and applies; scripts need his explicit approval), **1.3** the same from the JulOS assistant through an agent door that cannot publish. 1.0 (the automatic route) comes first.

## Rules special to this app

- **Static only.** A served site never runs code and never reaches the app's API, sessions or other sites: own origin per site, no cookie of the app on a site, strict headers, no script of the app on a site.
- **One host name (subdomain) per site,** no shared name with paths.
- **Only the owner (administrator) makes and changes sites** in 1.0.
- **Two states per site:** *draft* (preview only inside the app, only signed in) and *published* (reachable by its name). On a published site every saved file is live at once; no versions in 1.0.
- **Limits:** 200 MB and 2000 files per site, a single file at most 50 MB. Dot-files are never served; only safe content types; no directory listing.
- **One start template:** a plain "something is coming here" page.
- **Files** live in the app's volume and are part of its backup.
- **Everything the interface can do goes through the app's API** (so an agent connection can be added later without a rebuild).
- Everything in `CLAUDE.md` applies.

## Out of scope for 1.0 (see IDEAS.md)

Redirects and forms, paths under a shared name, several people with their own sites, more templates, an agent connection (MCP or API key), a site's folder in the hub's Files app (later: needs a path on the host), versions of files, a site builder, server-side code, databases, comments, own analytics, mail.

## Decisions of the owner (2026-11-24; confirmed 2026-11-25)

1. Only static files in 1.0.
2. One own name (subdomain) per site.
3. Only the owner creates sites (administrator).
4. Two states, draft and published; published files are live at once.
5. Publishing asks the proxy app automatically (its milestone 7); by hand until then.
6. 200 MB and 2000 files per site, 50 MB per file; no dot-files; safe types and headers.
7. One start template.
8. Files in the app's volume, in the backup.
9. Hub: sign-in next to the own account, `/api/about`, opens in the hub's window; the Files app link comes later.
10. An agent connection is wanted, after 1.0; the architecture must not block it.
