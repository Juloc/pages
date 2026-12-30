# State

Version 1.0.1-dev.13 (`Directory.Build.props`).

## What works

- Sites and files (upload also as ZIP), publish with the route at the proxy, previews, tiles, saved states of a site, own 404 page, QR code, AI tools and replacing a site's files from a script.

## Open

- One live site showed "route missing" (its route was set by hand at the proxy).
- A backup reported "not readable" for Pages.
- Ask base about general helpers for `HostMemory` and `SingleFlight`.
- Site kit and AI builder ([AI-SITES.md](AI-SITES.md)), not built.

## Not checked

- Folder upload with a real file picker, the sites port over real HTTPS behind the proxy, the app inside a real JulOS window, the limit of calls per minute and the bad-token lock.
