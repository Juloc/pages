# Working on Pages

One container plus PostgreSQL, built on the shared base (a copy in `base/`, see `base/VERSION`). The pages are built on the server from C# components; there is no build step for the browser.

- Rules: [CLAUDE.md](../CLAUDE.md) and [base/RULES.md](../base/RULES.md). How to build a page, a service, a component and the texts: [base/GUIDE.md](../base/GUIDE.md).
- The app's own code is in `src/Pages/`: its definition and the four calls in `PagesHost.cs`, the pages in `Pages/`, the services in `Service/`, the texts in `Texts/de.txt` and `en.txt`, the SQL in `Migrations/`. The sites port has its own small pipeline in `Serving/`. `base/` is a copy of the base and is not edited here.
- The parts of the interface with their code: `http://localhost:8080/base/catalog` (when the app runs).
- Run without Docker: a PostgreSQL, then `BASE_DB="Host=...;Database=...;Username=...;Password=..." dotnet run --project src/Pages`.
- Tests: `scripts/test.sh` starts a throwaway PostgreSQL in Docker and runs `tests/Pages.Tests`. Against a server of your own, set `BASE_TEST_DB` to its connection string and run `dotnet test --project tests/Pages.Tests/Pages.Tests.csproj`.
- The full check, which also runs on GitHub on every push to `dev`: `base/tools/check.sh` (the build, the file rules, the tests with the page budgets, the walkthrough). Its last line is `check: green` or `check: red (...)`.
- The page budgets (`PageBudgetTests`): every page with a fixed address is asked once with 10 000 made-up sites (`budget-seed.sql`) behind it; a page that needs more than 3 calls, 3 trips or 100 kB says why with `[Budget]`.
- The walkthrough: `base/tools/walkthrough.sh` opens every page at 375, 820 and 1440 px, with and without script. Rows for it are in `scripts/walkthrough-seed.sql`, deeper pages in `scripts/walkthrough-pages.txt`. It needs Docker and a Chromium.
- The README is the product page (DOC-01 to DOC-04): when something visible changes, run `dev/screenshots.sh` and look at the pictures in `docs/screenshots/` before they go in.
