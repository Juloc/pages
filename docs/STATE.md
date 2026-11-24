# State: where pages stands

Updated 2026-11-25 (after the orchestrator's review) by the project's own chat. Every session updates this page at the end of its work.

- **Nothing is built.** The repository holds the working rules, the agreed scope, the ideas list and an architecture draft. Local only.
- **Scope agreed** (2026-11-24, confirmed by the owner 2026-11-25 on the orchestrator's plan): [SCOPE.md](SCOPE.md), four milestones. The owner's first answers given in this chat (live at once, two roles, other limits) were replaced by that plan.
- **Architecture:** [ARCHITECTURE.md](ARCHITECTURE.md) was read by the orchestrator on 2026-11-25; its corrections are worked in (preview by token, split by port, shared-domain decision, `external` switch, per-endpoint upload limit, no `api_key` table, name rules, proxy interface).
- **Next step:** wait for the orchestrator's go (base 0.3.4 needed for the upload limit). Then: make the start app with `scripts/new-app.sh` of the base ( pages <scratch folder> --accent 215 --title "Pages"`, bring it into this repository, merge the template's `CLAUDE.md` rules with ours, report what was merged. Then milestone 1 in runnable slices (`nice -n 10`, no push).
- **Depends on the proxy app** (`caddy`): its milestone 7 (version 1.1). The interface in the architecture is an assumption to be confirmed there.
- The family's plan is in the hub's repository (`docs/BASE.md`) (read-only).
