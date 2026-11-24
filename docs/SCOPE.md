# Scope: what we build now

Status: **draft, not agreed.** The first job of the project's own chat is to turn this page into an agreed scope with the owner (ask him one question at a time, with a proposal each). Nothing is built before that.

## What the owner said (2026-11-24)

- Mini-sites are **a project of their own**, not a feature of the proxy app.
- **With the proxy app integrated:** making a site gets its host name, route and certificate without a further step.
- **Automatic through the hub:** opened through the hub with the one sign-in; as little to do by hand as possible.
- Today one mini-site exists in the old proxy interface (a small static page under its own host name). It needs a home before the old interface is switched off.

## Proposal for the goal (to confirm)

From the phone or the desktop, opened through the hub: I give a site a name, put files into it (upload, a small editor, or the hub's Files app), see a preview, and it is reachable under its host name with a valid certificate a moment later, without touching the proxy.

## Proposal for version 1.0 (to confirm, shorten or reorder)

1. **Sites and files:** a list of sites; a site is a name, a folder, on or off; upload of files and folders, rename, delete, a text editor for small files, a preview; limits for size and count.
2. **Serving:** the app serves every site itself on one port, picked by host name, with safe headers, no directory listing, a default page for unknown names.
3. **The proxy app:** on "publish" the app asks the proxy app for the host name (milestone 7 of the proxy app's scope: an app asks, inside limits the owner set once); the state is shown (asked, active, refused, certificate pending); "unpublish" takes the route away. Until that exists in the proxy app: a clear instruction which route to add by hand.
4. **The hub:** the base's sign-in through the hub, the app's self-description (`/api/about`), a site's folder reachable for the hub's Files app.

## Questions for the owner (each needs a proposal when asked)

- Only static files, or also redirects and a simple form (contact) later?
- One host name per site, or also paths under one name?
- Who may make sites: only the owner, or people with a role?
- Does a site have a draft and a published state, or is every saved file live at once?
- Limits per site (size, number of files), and which file types are refused?
- Templates (a "coming soon" page, a link page) in 1.0 or later?
- Where do the files live (a volume of the app), and are they part of the app's backup?

## Out of scope until the owner says otherwise

A site builder, server-side code on a site, databases for sites, comments, analytics of its own (the proxy app has statistics), mail.
