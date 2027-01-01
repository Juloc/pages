# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## Unreleased (1.0.1)

- Long windows scroll on a phone, a loading bar in the JulOS window, right click wherever there is a menu, no letter behind app pictures
- The icon of the app is the family's picture everywhere, and the bar over its window has the page's colour (base 2.0.1-dev.192)
- Whoever loses access loses it here at once: keys, links and what still runs
- A person's websites are removed only once the person is really deleted
- Several accounts on one computer: switch between them from the desk; every app shows only the person at the desk
- A page no longer fails now and then right after somebody clicked on; the newest shared parts
- A turned phone keeps the phone view, ways out of an app stay inside the desk, an open page notices a new version
- Language, light or dark, colour, density and time zone come from JulOS; each may still be set here
- In JulOS on a phone a reload brings back this page, pulling down reloads only this app; a search in a list starts with Enter or the magnifier
- New framework: calmer pages that no longer move while they load, and the next page can be used at once
- Every page has one list of actions at every width, no press changes a page by script, dialogs are windows over the page, phone messages arrive at once
- Pages no longer move while they load on a slow connection, and no page goes through a service worker any more; notifications stay.
- The app keeps its bar of places inside JulOS on a phone; wide windows on a computer.
- The newest shared base (2.0.1-dev.135): one look with the other apps, back leads where you came from, and a refused permission says why.
- New: drop or choose one ZIP file in a site's upload box and its files arrive with their folders, as if you had chosen the folder. A ZIP that does not fit changes nothing.
- New: a site can have its own page for wrong addresses: upload a file named `404.html`. The tab Address says whether there is one.
- New: the tab Address of a published site shows its address as a QR code.
- Changed: the start page shows your sites as tiles: state, name, address (a click opens the website in a new tab once it is online), space and number of files, and when the files were last changed, on the page, by a script or by an AI.
- New: an AI can look at everything of your sites: one site with its address, the text of a text file, and the settings (never the key of Caddy).
- New: an AI can write one or several files of a site, rename or move them, and remove them (a removal asks you each time). Every one of these keeps the state before, so it can be taken back.
- New: an AI can create and rename sites, take one off the net, ask for its address again, make a preview link and test the proxy app. Publishing, loading from other servers and changing the settings ask you each time. The key of the proxy app stays with you.
- Changed: a deleted site is kept for 30 days before it is deleted for good, and deleting no longer asks for your password or passkey again. An AI can delete a site (it asks you each time), and you can restore it from "What my AI did".
- New: every change of a site's files saves a state (an upload, a replace by a script or an AI, a move, a delete), so nothing is lost: the files before a change are kept (the newest 20 states and every state of the last 30 days). An AI can list the states, see what one changed, take a change back and bring an earlier state back; a script that replaces all files keeps working as before.
- New: the page of a site has three tabs, Files, States and Address. Under States you see every saved state, what it added, changed and removed, and bring one back with one press; "Undo" takes that back.
- New: deleted sites are listed under "Deleted sites" for 30 days and can be restored there, as drafts; right after deleting you can also press "Undo".
- New: update a site from a script with a key. A script or an AI replaces all files of one of your sites (a status page, say) with an access token (Settings > Access tokens); you free the write once under Settings > AI tools. The site stays as it is (name, address, published or draft).
- Changed: JulOS's store can link a running Pages again (an install link from the same hub keeps people and roles; a first link keeps the local accounts; a person of JulOS gets their plain name back once it is free; base 2.0.1-dev.43).

## 1.0.0 (2026-12-15)

- New: one upload box for files and folders; it sends as soon as you choose or drop. One folder alone becomes the site; several folders keep their names.
- New: a tap on a file opens it for editing (text) or downloads it; the other actions are in the row's menu. One state line says where a site stands.
- New: the preview opens in a new tab.
- New: when a person is deleted, their sites are deleted with them.
- Changed: the settings refuse a sites domain or preview host that would cover the address of the app itself, so you cannot lock yourself out.
- Changed: the limits are 50 MB per file and 200 MB per site in decimal units, as the meter shows them.
- Fixed: a crash in the middle of overwriting a file no longer sends the old file to the quarantine; the start-up repair puts back the version that was saved.
- Added: the image is published as `ghcr.io/juloc/pages` on every version tag (dev tags too), and `store/install.json` lets the docker app's store install the app.
A new interface and a new Compose layout. Your sites, their files and their addresses stay as they are.

- New: every screen is built on the server and works without script; script only makes it nicer.
- New: upload a whole folder at once, with its folders kept; a refused path is named.
- New: the state of a site's address (asked, certificate pending, active, refused) updates live on the site page while it is made, with the reason when it is refused.
- New: the settings page holds the domain, the preview address, the proxy app and the usual account settings.
- Changed: the Compose file is minimal (the app and its database, two volumes, no database port); the sites are on port 8081 of the machine.
- Changed: the image checks its own health.

What to do when updating:

- Back up the volume first (the volume `data` of the stack, and `db` in the root layout).
- Use `deploy/stack/docker-compose.yml`: it keeps the existing volume and its database password file, so nothing is lost and the app is not locked out of its database.
- Never use `down -v`: it deletes the volumes.

## 0.2.1 (2026-12-04)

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
