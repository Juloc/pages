# pages: working rules

An app of the owner's family for mini-sites: small static websites, each a name plus a folder of files. Built on the shared base of the app family. base version: **2.0.1-dev.135** (the copy in `base/`). The owner's ground rules apply on top (the agent rules; on the owner's machine they load from `~/.claude/CLAUDE.md`).

**Before any work in this repository read `docs/WORKING-RULES.md` (the full rules and the map) and `docs/STATE.md`. Look rules up by number in `base/RULES-INDEX.md` when it exists, else `grep -n 'RULE-ID' base/RULES.md`; never read RULES.md, GUIDE.md or DECISIONS.md whole.**

- The sites are public, the app is not: a served site can never reach the app's own API, sessions or other sites.
- Nothing private in the repository (SEC-06): no real domain, address, host name or account; examples use example.com. Never type a real password.
- `base/` is a copy and is never edited here (CODE-07); changes go through the base repository and `scripts/sync-base.sh`.
- No new packages, no build step in the browser, no variables in the Compose file (CODE-02, CODE-06, OPS-02).
- Verify by running (TEST-02) and say what was not checked.
- Report to the owner in German, short; files in English.
- Chats commit, push and merge into `dev` on their own (agent rules C-04). Releases (`dev` into `main`, tag, GitHub Release) and the deployment need the owner's yes.
