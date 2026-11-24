# State: where pages stands (hand-over page)

Updated 2026-11-24 by the orchestrator. Every session updates this page at the end of its work.

- **Nothing is built.** This repository holds the working rules and a scope draft. It is local only.
- **Next step:** agree [SCOPE.md](SCOPE.md) with the owner (his words and the open questions are in it). Then `docs/ARCHITECTURE.md`, then the start project from the base.
- **Wait for the base's new look** (0.3.x, being approved by the owner) before the start project is made with the base's `scripts/new-app.sh`; the orchestrator does that step or tells you when to.
- **Depends on the proxy app** (`caddy`, also not built yet): its milestone 7 "routes asked for by an app of the family" is the automatic part. Read its scope at the proxy app's scope (`docs/SCOPE.md` in its repository) (read-only for you) and keep the two pages consistent: say so in your report when something there has to change.
- The family's plan (sign-in through the hub, roles, the contract `/api/about`) is in the hub's repository, the hub's repository (`docs/BASE.md`) (read-only for you).
