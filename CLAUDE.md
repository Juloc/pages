# Pages: start here

Keeps a person's small static websites: put files in, look at the draft, publish it under its own address.

Built on the shared framework.

`base/` is a copy and is never edited here; a fault or a missing part is mended in the base repository. How an app is built: [base/START.md](base/START.md). What runs and what is open: [docs/STATE.md](docs/STATE.md).

## Special here

- The sites are public, the app is not: a served site never reaches the app's API, sessions or other sites (own origin per site, strict headers); the port split comes first in the pipeline.
- `src/Pages/Serving` is its own small pipeline (sites port 8081 and preview host), branched before `UseBase`.
- Sites are precious: commit in the database before moving files, never lose a file on a rename; an update takes a backup of the volume, never `down -v`.
- `deploy/stack` keeps the volume layout with its password file of the running stack.
- The route of a site at the proxy is made by the app; a hand-set route shows as "route missing".

## Where things are

| Path | What |
|---|---|
| `src/Pages/Serving` | public serving and previews |
| `src/Pages/Logic/Sites` | files, versions, publishing |
| `src/Pages/Logic/Proxy`, `src/Pages/Integrations/Proxy` | routes at the proxy |
| `src/Pages/Service` | one class per operation, also the AI tools |
| `src/Pages/Workers` | route job, bin |
| `deploy/stack` | the production stack |
| `store/install.json` | the store entry |

## Look up when needed

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): design and security borders
- [docs/DECISIONS.md](docs/DECISIONS.md): why things are as they are
- [docs/SCOPE.md](docs/SCOPE.md): what Pages is and is not
- [docs/AI-SITES.md](docs/AI-SITES.md): site kit and AI builder, not built
- [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md): build and test (`scripts/test.sh`)

## Run and check

- Run: `docker compose up -d --build`; without Docker see [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).
- Test what you changed: `devq nice -n 10 dotnet test --project tests/Pages.Tests/Pages.Tests.csproj -- --filter-class "*<Name>*"` with `BASE_TEST_DB` set. `scripts/test.sh` starts a throwaway database. All checks run on GitHub on every push to `dev`.
- Quick to the dev server, tests run beside it on GitHub; only what touches data, database, sign-in or rights, and a release, waits for green.
