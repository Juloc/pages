# Site kit and AI builder (plan for 1.1 and 1.2)

Status: **planned with the owner on 2026-11-27, nothing built.** Decisions are at the end. Version 1.0 (the automatic route, milestone 3) comes first. Implementation goes slice by slice to a Sonnet agent with the brief of that slice; this page is the brief's source.

## Goal

"Bau mir eine Seite für …": the owner says what a site is for, in pages (1.2) and later in the JulOS assistant (1.3). An AI makes a draft from pages' own **site kit** (components and themes for public sites), the owner looks at it in the preview, asks for changes in plain words, and publishes it himself. Every site, also a hand-made one, can use the kit.

## Why a kit of its own (not the base's kit)

The base's kit is for signed-in app interfaces: it needs the app's scripts, its shell and its strict content policy. A public site needs something else: static, fast, readable without script, printable, with a choice of looks. So pages brings a small kit for sites, in the same spirit (own code, no library, no build step, light and dark).

## The site kit (1.1)

### Where it lives and how a site uses it

- Files in the app (`src/Pages/SiteKit/v1/`, embedded), served by the **sites port** for every site under the reserved path **`/_kit/v1/`**: `kit.css`, `kit.js` (small, optional), `icons.svg` (a sprite), `catalog.html` (every component with its markup).
- Same origin as the site, so the site's policy (`'self'`) allows it; answers carry the site headers plus `Cache-Control: public, max-age=31536000, immutable` (the version is in the path; a new kit is `/_kit/v2/`, old sites keep `v1`).
- `_kit` as the first path segment of an upload or a move is refused (`path_reserved`), so a site cannot shadow the kit.
- A page uses it with two lines: `<link rel="stylesheet" href="/_kit/v1/kit.css">` and, only if it needs it, `<script src="/_kit/v1/kit.js" defer></script>`; the theme is an attribute on `<html>`: `<html lang="de" data-theme="familie" style="--k-accent:#2d6cb0">`.

### Themes (first four)

| Theme | Look | Light/dark |
|---|---|---|
| `schlicht` | white and grey, much space, one quiet accent; legal and info pages | follows the device |
| `familie` | close to the family's apps: tonal surfaces, round shapes, accent chosen per site (`--k-accent`) | follows the device |
| `verspielt` | strong colours, big type, playful shapes; invitations, parties, hobbies | follows the device |
| `dunkel` | dark background, clear type; portfolio, projects | always dark |

A theme only sets tokens (colours, type scale, radius, shadow, spacing); every component reads the tokens, so a new theme is one block of CSS.

### Components (classes start with `k-`)

Layout: `k-page` (centred column), `k-wide`, `k-head` (name or logo, `k-nav` with links; on a phone a menu that opens without script through `<details>`), `k-foot`.
Blocks: `k-hero` (big title, line, one or two buttons, optional picture or shape), `k-section` (+ `k-section--tint`), `k-prose` (running text, headings, lists), `k-cards` + `k-card` (grid of 1 to 3 columns), `k-links` (link page: big buttons stacked), `k-features` (icon, title, text), `k-figure` and `k-gallery` (pictures with captions), `k-quote`, `k-faq` (`<details>`), `k-event` (date, time, place, map link), `k-contact` (mail, phone, address), `k-legal` (layout for imprint and privacy text), `k-btn` (+ `--ghost`), `k-badge`, `k-divider`.
Pictures without a photo: `k-icon` (from `icons.svg`, the same glyphs as the family's icons), `k-shape` (gradients, blobs, patterns in theme colours), `k-placeholder` (a visible box with a description of the photo that belongs there).
Every component works without script; `kit.js` only adds comfort (closing the phone menu after a click, section switching by path like the old mini-site, a copy button). Phone first, readable at 320 px, prints cleanly.

### Start templates (1.1, also used without AI)

"New site" offers a theme and a layout: **Info page** (hero, text, contact), **Link page** (avatar, name, links), **Event** (hero, `k-event`, FAQ, contact), **Portfolio** (hero, gallery, about), **Legal** (imprint and privacy in `k-legal`), **Empty**. A template is a folder of files written into the new site; after that the files are the site's own.

## The AI builder (1.2)

### Where the AI comes from

Only the **JulOS AI gateway** (`/api/ai/v1`, its key per app; see the hub's `docs/AI-GATEWAY.md`). In pages: a settings card "KI über JulOS" with the address, the key (stored with the base's `SecretBox` under an owner id of its own, never shown again), a switch, the model (from `GET /models`, `default` preselected) and a "Test" button (`GET /models` and `GET /usage`, shows the budget). **Without a working gateway the AI buttons are not shown**; everything else works as before (CODE-01).

### What the owner sees

- On the list of sites: **"Mit KI erstellen"**: a dialog with a name, "what is it for" (free text), theme (or "let the AI choose"), language (de/en), and optionally pictures to upload and use. It creates a draft site and the first proposal.
- On a site: a panel **"KI"**: the conversation of this site (the owner's instructions and the AI's short summaries), an input "what should change", and the current **proposal**: the list of files it adds, changes or deletes, the scripts it contains, a "Vorschau" button, **"Übernehmen"** and "Verwerfen". "Neu beginnen" clears the conversation.
- While the AI works: "KI arbeitet …" with a cancel button; the page can be left and the result waits.

### Proposals: the AI never writes the site directly

A published site is live at once, so the AI must not touch its files. Every answer of the AI becomes a **proposal**:

- Table `ai_proposals` (id, site id, created, state `running | ready | failed | applied | discarded`, summary, error code, `has_scripts`, `instruction`) and its files in `<data>/proposals/<id>/…` plus a list of deletions. One running proposal per site, two in total (the gateway allows two at a time per app). A newer proposal discards an older unapplied one. Proposals older than 7 days are removed.
- **Preview of a proposal:** the preview link (the preview host, token and cookie as built) can be bound to a site **and** a proposal; the preview host then serves the proposal's file where there is one, hides deleted ones, and the site's files otherwise.
- **Übernehmen** writes the proposal's files through the normal file store (the same limits, paths, temp file and rename, audit `site.ai_apply`). A draft stays a draft; a published site changes live, which the button says.
- **Scripts:** a proposal with any script (a `.js` file, a `<script>` element, an `on…=` attribute, a `javascript:` link) shows every piece of code in the apply dialog, and "Übernehmen" needs the tick **"Ich habe die Skripte gelesen und gebe sie frei"** (audit `site.ai_scripts_approved` with the file names). The kit's own `kit.js` is not counted. The site's policy already stops a script from sending data to other servers (`connect-src 'self'`), from framing, and from forms to elsewhere.

### What is sent to the AI

One `POST /chat` (not streamed, `maxTokens` 16384, the chosen model and effort `medium`):
- **System message:** the rules (output format, only kit components, no external resources except plain links, accessible markup, language), the kit's reference (`SiteKit/v1/SPEC.md`: every component with its markup, about 6 to 8 KB), and one example page.
- **Context:** the site's text files (html, css, js, md, txt, json, svg; at most 120 KB in total, the largest left out with a note), the names, sizes and the owner's descriptions of the other files (pictures are not sent as data), the theme, and the last 10 turns of the conversation.
- **The instruction** of the owner.
Nothing else: no settings, no other site, no address of the server.

### What comes back, and how it is checked

The AI answers with one JSON object (and nothing else): `{"summary": "…", "files": [{"path": "index.html", "content": "…"}], "delete": ["old.html"], "theme": "familie"}`. pages:
1. Takes the first JSON object of the text (tolerates a code fence around it); if it does not parse, asks once more with the error; then the proposal fails with `ai_bad_answer`.
2. Checks every path with the site's path rules plus: only `html, css, js, svg, md, txt, json, webmanifest`; nothing under `_kit/`; at most 30 files, 300 KB each, 1 MB in all; the site's limits still hold.
3. Checks the markup: no `<iframe>`, `<object>`, `<embed>`, `<base>`, no `<meta http-equiv="refresh">`; `src` and `href` of scripts, styles, pictures and fonts only to the site itself or `/_kit/`; plain links may point anywhere (`https:` and `mailto:` and `tel:` only). A breach does not fail the proposal: the piece is removed and listed under "von pages entfernt".
4. Marks scripts (see above).
The owner's instruction and the AI's text are stored only in `ai_turns` and `ai_proposals` of this app (the gateway stores no text); they go with the site when it is deleted.

### Errors the owner sees

Mapped from the gateway's codes: `ai_disabled`, `provider_unverified`, `provider_off`, `provider_not_ready` ("KI in JulOS ist nicht bereit"), `budget_exceeded` (with the time it resets), `plan_limit`, `rate_limited`, `too_many_requests` ("gerade ausgelastet, gleich nochmal"), `invalid_key` (the settings card says so), `timeout`, `provider_error`, `request_too_large` ("die Seite ist zu groß für die KI; nimm Dateien heraus"), and pages' own `ai_bad_answer`. A failed proposal keeps the instruction, so "Nochmal" repeats it.

## The JulOS assistant (1.3, after the assistant exists in JulOS)

**Update 2026-12-16:** the door is now the base's own tool door (`POST /api/mcp/v1`, access tokens of the base, nothing built twice); it offers the tools `read_sites`, `read_site_files` and `replace_site_files` (replace all files of one existing site; the owner frees that write once on `/settings/ai-tools`), and the own door described here is not built. Original plan: pages declares an own door of the base (`BaseAppOptions.Doors`, SEC-07) at `/api/agent/v1` with a key per client (stored as SHA-256, shown once, created in pages' settings). Tools: `sites_list`, `site_create`, `site_files` (read), `ai_request` (an instruction for a site, returns a proposal id), `proposal_status` (with the summary and a preview link for the owner). **No tool applies, publishes, deletes or changes settings**: those stay the owner's buttons in pages. The JulOS assistant gets a tool "Seite bauen" that calls these. Details are planned when the assistant is built.

## Security, said once

- AI content is foreign content: it only ever becomes a proposal, the owner applies it, scripts need a separate tick. Sites stay on the family's domain under the conditions written in ARCHITECTURE.md ("Shared domain"); the review's precondition for other publishers still holds for anything without the owner's apply.
- The gateway key is a secret of this app (encrypted, never shown, never logged); the door key of 1.3 is a hash only.
- No new package: the JSON is parsed with `System.Text.Json`, the markup is checked with a small own scanner (tags and attributes, not a full HTML parser), tested against a list of tricky inputs.

## Slices (each one a Sonnet brief; each ends runnable, tested, looked at, committed)

| Slice | Content | Done when |
|---|---|---|
| **K1** kit | `SiteKit/v1/` (kit.css with the 4 themes, kit.js, icons.svg from the family's glyphs, SPEC.md, catalog.html), served at `/_kit/v1/` on the sites port, `_kit` reserved for uploads | the catalog opens on a test site in all 4 themes, phone and wide, light and dark; tests: kit served with headers, upload under `_kit` refused |
| **K2** templates | the 6 start templates; "New site" dialog with layout and theme; the old start page stays as "Empty" | each template opens as a new site and passes the markup check of A3 |
| **A1** gateway | settings card, encrypted key, client for `/models`, `/usage`, `/chat` behind an interface, a stand-in gateway for tests | test against the stand-in for every error code; card shows budget |
| **A2** proposals | tables, proposal files, preview bound to a proposal, apply and discard, script detection and the tick | tests: preview shows proposal over site, apply goes through limits, scripts need the tick, published site warns |
| **A3** builder | prompt building, answer parsing, the markup check, the dialog and the KI panel, background job with cancel | tests with recorded answers (good, broken JSON, breaches); one run against the real gateway with the owner's yes |
| **A4** release | real gateway key for pages in JulOS (the owner creates it), release 1.2, deploy with his yes | the owner builds one real site with it |

## Decisions of the owner (2026-11-27, by form)

1. Ask in **pages first**; the JulOS assistant later (1.3).
2. pages gets **a site kit of its own**; the AI builds from it.
3. **Several themes**: schlicht, familie (JulOS-like), verspielt, dunkel.
4. The AI makes a **draft, refined in conversation**; only the owner publishes.
5. The AI delivers **HTML using the kit**, editable by hand afterwards.
6. **Scripts allowed, with a check**: shown separately, applied only after the owner's explicit approval per site.
7. Pictures: **his uploads, kit icons and shapes, and placeholders**.
8. Order: **the automatic route first (1.0), then the kit and the AI**.
9. Preview host: **a name below the app's own host** (`preview.<app host>`; the real name is set on the server, not in the repository; it needs its own certificate, a one-level wildcard does not cover it).
10. **Without JulOS the AI buttons are hidden**; no AI key of pages' own.
11. Way of working: **planned with Opus, built with Sonnet**.
