# State: where pages stands

Updated 2026-11-24 by the project's own chat. Every session updates this page at the end of its work.

- **Nothing is built.** This repository holds the working rules and the agreed scope. It is local only.
- **Scope agreed 2026-11-24:** [SCOPE.md](SCOPE.md) (five milestones, static only, one host name per site, two roles, live at once, limits).
- **Next step:** write `docs/ARCHITECTURE.md` (data in plain SQL, folder layout and serving by host name, the headers that keep a site away from the app, limits, the contract with the proxy app, the hub's Files access). No feature code before it.
- **Wait for the base's new look** (0.3.x, being approved by the owner) before the start project is made with the base's `scripts/new-app.sh`; the orchestrator does that step or tells you when to.
- **Depends on the proxy app** (`caddy`): its milestone 7 (version 1.1, after its switch) is the automatic part. Consistent so far: `caddy` names `pages` as the first app and plans limits per domain and name pattern. To say to the orchestrator: milestone 4 stage A (route by hand) is needed because `caddy` 1.1 comes after the old mini-site must move, and the old mini-site may need a home in `pages` before `caddy`'s milestone 6.
- The family's plan is in the hub's repository (`docs/BASE.md`) (read-only).
