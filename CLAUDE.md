# pages: working rules

An app of the owner's family for mini-sites: small static websites, each a name plus a folder of files. Built on the shared base (the copy will come into `base/` with the base's `scripts/new-app.sh` once the scope is agreed; until then this repository holds only documents).

1. **Scope first.** Read [docs/SCOPE.md](docs/SCOPE.md) and [docs/STATE.md](docs/STATE.md) before starting. One milestone is open at a time; the design is in `docs/ARCHITECTURE.md` before any feature code; new ideas go into `docs/IDEAS.md`. Update `docs/STATE.md` at the end of your work.
2. **Every app of the family works alone.** The hub adds one sign-in and the proxy app adds routes and certificates; without them the app still serves its sites on its own port.
3. **The sites are public, the app is not.** What visitors upload nothing to: only signed-in people change files. A served site can never reach the app's own API, sessions or other sites (own origin per site, strict headers, no script of the app on a site).
4. **Nothing private in the repository:** no real domain, address, host name or account; examples use `example.com`.
5. **Small and readable**, plain SQL, no build step in the browser, no new packages (the rulebook of the base applies once it is copied in).
6. **Verify by running**, at phone width and wide, light and dark. Say what was not checked.
7. **Releases, the GitHub repository and the deployment are the orchestrator's** (the session in the hub's project) and need the owner's yes. Report to the owner in German, short; files in English.
