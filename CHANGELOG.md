# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## 0.2.1 (2026-12-01)

- Fix: the list of routes from the proxy app (`{"items": [...]}`) was not read, so a published site stayed "asked" with "proxy unreachable" although its route was live.

## 0.2.0 (2026-12-01)

The automatic route: publishing asks the proxy app for the route and the certificate.

- A client of the proxy app's door (`/api/apps/v1`, a bearer key): settings card "Proxy app" (address, key, on or off, "Test connection" with the number of routes in use), kept in instance settings, the key encrypted and never shown.
- One background job brings the wish (`route_want`) and the proxy's state together: publish asks, take back removes, rename and delete leave a removal that is retried; polling every 5 s, 30 s, 2 min while something waits; 20 requests and 8 changes a minute at most; a refusal is never asked again by itself ("Ask again" is the owner's button); a wrong key stops the client, an unreachable proxy keeps the last state.
- The site page shows the route state, the reason in words, the certificate's end date, "Check now" and "Ask again". Without the client everything works as before (hand instruction).
- New in the stack file: the app joins the external network `proxy`.
- Per-site switch "Every unknown address shows the start page" (off by default): an unknown path answers 200 with the site's root `index.html` instead of 404; dot-files, invalid paths and `/_kit/` stay 404. Migration 004.
- Migration 003: route columns on `sites` and the table `route_removals`.

## 0.1.1 (2026-11-27)

- The hand instruction for a route named the port inside the container (8081). A new setting "Sites target" (where the proxy reaches the sites port, for example the port the stack publishes) is shown instead; without it the text says that 8081 is the port inside the container.

## 0.1.0 (2026-11-27)

The first release: enough to serve small static sites, with the route added by hand in the proxy.

- Sites and files: create, rename, delete; upload files and folders, a small text editor, limits (50 MB per file, 200 MB and 2000 files per site).
- The sites port: each published site under its own host name, strict headers, one 404 for drafts and unknown names.
- Publish and take back; a preview of drafts on a preview host of its own.
- Sign-in through the hub next to the own form, `/api/about`, opens inside the hub's window.
- Not yet: the automatic route through the proxy app (milestone 3); until then the app shows which route to add by hand.
- Made from base 0.3.4 with `new-app.sh`.
