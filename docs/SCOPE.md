# Scope: what we build now

Status: **agreed with the owner, 2026-11-24.** Changes only with his yes. New ideas go into `docs/IDEAS.md`.

## Goal

From the phone or the desktop, opened through the hub with its one sign-in: I give a site a name, put files into it (upload or a small editor), see a preview, and it is reachable under its own host name with a valid certificate, without touching the proxy by hand. Every site is a small static website: a name plus a folder of files.

`pages` is a project of its own (not a feature of the proxy app). It works alone on its own port; the hub adds the sign-in, the proxy app adds route and certificate.

## Facts from the neighbouring plans

- **Proxy app (`caddy`):** the automatic route is its milestone 7, planned for version 1.1, after its switch from the old installation. Until then `pages` shows which route to add by hand. The old mini-site must live somewhere before that switch: in `pages` if it exists by then, otherwise as a tiny container.
- **The proxy app's frame for such a request:** which domain, which name pattern, only to the app's own address, public or protected; each app has its own key. "Refused" is a normal state in `pages`.
- **Family base:** one sign-in through the hub (OpenID Connect) makes the app's own session; two roles; `/api/about` is the self-description; the app keeps its own sign-in form too.

## Version 1.0: milestones (one open at a time, each ends in something to open)

| # | Milestone | Done when |
|---|---|---|
| 1 | **Sites and files** | In the app I create a site, upload files and folders, rename and delete, edit a small text file, and see a preview. Limits are enforced. A new site starts with one plain `index.html`. |
| 2 | **Serving** | The same app serves every site on its own port, chosen by host name; "off" makes a site unreachable at once. Safe headers, no directory listing, a plain default page for unknown names. Tested with a host name set by hand. |
| 3 | **The hub** | Sign-in through the hub (silent when opened there), the app's own form kept, roles, `/api/about`, a site's folder reachable for the hub's Files app. |
| 4 | **The proxy app** | Stage A: the app shows which route to add by hand, and the state of the site. Stage B, when `caddy` 1.1 exists: "publish" asks for the host name; the state is shown (asked, active, refused, certificate pending); "unpublish" takes the route away. |
| 5 | **The old mini-site** | The owner's existing mini-site lives in `pages` (his yes before anything is moved). |

## Rules special to this app

- **Static only.** A served site can never run code, and never reaches the app's API, sessions or other sites: own origin per site, strict headers (fixed type list, `nosniff`, a CSP), no script of the app on a site.
- **One host name per site,** no paths under a shared name.
- **Live at once:** every saved file is live; the only switch is "off" per site.
- **Roles:** administrator changes, viewer only looks.
- **Limits:** 50 MB and 2000 files per site, 500 MB in total. No file type is refused, but nothing is ever executed and types come from a fixed list.
- **Files** live in a volume of the app and are part of the app's backup (the base's hooks).
- Everything from `CLAUDE.md` applies (nothing private in the repository, `example.com` in examples, small and readable).

## Out of scope until the owner says otherwise

A site builder, server-side code, forms, redirects, paths under one name, a draft state, templates (a "coming soon" page, a link page), databases for sites, comments, analytics of its own (the proxy app has statistics), mail.

## Decisions of the owner (2026-11-24, asked one by one)

- Only static files in 1.0; redirects maybe later, forms and server code out.
- One host name per site, no paths.
- Two roles: administrator changes, viewer only looks.
- Every saved file is live at once; "off" per site; a draft state later.
- Limits: 50 MB and 2000 files per site, 500 MB in total; no type refused, nothing executed.
- Templates later (taken as proposed, no objection): a new site starts with one plain `index.html`.
- Files in a volume of the app, part of its backup (taken as proposed, no objection).
- Earlier the same day: mini-sites are a project of their own; integrated with the proxy app and automatic through the hub; the existing mini-site needs a home before the old proxy interface is switched off.
