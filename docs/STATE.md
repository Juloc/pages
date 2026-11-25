# State: where pages stands

Updated 2026-11-25 by the project's own chat. Every session updates this page at the end of its work.

- **Scope agreed** (2026-11-24, confirmed 2026-11-25): [SCOPE.md](SCOPE.md), four milestones. **Architecture** read by the orchestrator, corrections worked in: [ARCHITECTURE.md](ARCHITECTURE.md).
- **Built (local, nothing pushed):** the start app from base 0.3.4 (accent 215, `check-app.sh` clean), merged `CLAUDE.md`.
  - **Milestone 1a** sites: table, API (create with start template, rename, `external` switch, delete), name rules with tests.
  - **1b** files: index, upload streaming with the limits, temp file and rename, move, delete, path rules, editor save; tests for names, paths, content types, limits (77 pass).
  - **1c** pages on the kit: list of sites, one site with its files (menu per file, text editor in a dialog, upload files and folder, new file), limits shown, German and English, globe icon. Checked wide light and phone dark in the Browser pane.
- **Open: 1d the preview.** The experiment shows that the designed preview (sandbox on the app origin) loads nothing; see the end of ARCHITECTURE.md. Proposal: preview on the sites port (milestone 2). Waiting for the orchestrator's decision.
- **Not checked:** upload with the real file picker (the PUT is checked with fetch), a folder upload, very large files in the browser, wide dark, phone light, the editor on a phone, German text lengths in dialogs on a phone.
- **Not done on purpose:** the domain setting and host name display (milestone 2/3), publish and the proxy client (milestone 3), the hub card (4).
- **Needs a decision by the orchestrator:** the base's `RULES.md`/`SecurityHeaders` leave no room for framed or differently-headed answers of the app port; site serving gets its own pipeline anyway (milestone 2).
- Depends on `caddy` 1.1 for the automatic route (an assumption in the architecture); the family's plan: the hub's repository (`docs/BASE.md`).
