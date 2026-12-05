# Moving Pages to base 1.0

Written by `scripts/migrate-1.0.sh` (base 0.3.4 to 1.4.0). The database does not change: the migrations stand as they are, so the old version can be started again from the old branch. A work note: it goes away when the move is done.

## What the script did

- base/ renewed: 0.3.4 -> 1.4.0 (release v1.4.0)
- Directory.Packages.props merged: the base's versions for the base's packages
- Dockerfile: the line that copies base/ui is gone (the 1.0 modules carry their own look)
- src/Pages/Pages.csproj: references Base.Ui, Base.Accounts and Base.Web
- Pages.slnx: the modules of base/ listed again
- folders in src/Pages: Data, Logic, Service, Pages, Components, Texts, Assets (the layers; put a topic folder inside a layer that holds more than a few files: Service/Items/, Pages/Items/; Integrations/ and Workers/ only when the app has such code, decision 330 D)
- Migrations/ stays where it is (the set name and the numbers are not touched: the database stays as it is, DATA-02, DATA-04)
- src/Pages/Pages.csproj: embeds Texts, Assets/app.css and the files beside the pages
- Assets/app.css: the app's colour (--accent-hue: 215;); the other rules of wwwroot/app.css are hand work (page styles)
- Texts/de.txt and Texts/en.txt written (141 and 141 texts)

## What is left, in this order

1. **The definition and the four calls.** Replace `Program.cs` by the app's definition (id, name, description, icon, roles with their permissions, migrations, settings) and the four calls of the base: `AddBase`, `StartBaseAsync`, `UseBase`, `MapBase`. The start app is the example: `samples/StartApp/StartAppHost.cs` in the base repository. Keep the migration set's name (see its `MigrationSet.FromAssembly` call today): the checksums of the applied scripts belong to it.
2. **Every endpoint becomes a service** (stubs below): the SQL moves as it is, into `Logic/` when it is a rule of more than one statement, else into the service; the input check becomes the service's `Validate`. Put each service, record and page in the topic folder of its subject (`Service/Items/`, `Data/Items/`, `Pages/Items/`) once a layer holds more than a few files; code that calls another system goes to `Integrations/`, a background or timed job to `Workers/` (the layout, decision 330 D; `check-app.sh` warns, from base 1.2 it fails). A JSON door stays only for a caller that is not a page.
3. **Every JavaScript page becomes a C# page** from the components (stubs below; look at `/base/catalog` of the running app). This is the real work. A page loads its data with one service call, then renders; it never writes SQL.
4. **`wwwroot/app.css` becomes page styles**: `Pages/<Name>/<Name>Page.css`, with the base's tokens and classes. Then remove `wwwroot/app.js`, the page scripts, `index.html` and `i18n/`.
5. **The texts**: look at the keys that changed (below), write the texts the new pages need into both files.
6. **The tests** are pointed at services and pages; add the rows of every list to `tests/Pages.Tests/budget-seed.sql` and keep `PageBudgetTests` (from `new-app.sh`: copy `AppKit.cs`, `PageBudgetTests.cs` and `budget-seed.sql` from a fresh app).
7. **The walkthrough**: `scripts/walkthrough-seed.sql` and `scripts/walkthrough-pages.txt` for the new pages; `dev/screenshots.sh` `PAGES` with their addresses.
8. `base/tools/check.sh` until it says `check: green`; the CI workflow and the Dockerfile as `new-app.sh` writes them today (a database service for the tests).

## Roles today

Roles of the app (each gets its permissions in the new definition; `admin` holds all):

- `admin`

## Endpoints to services

```csharp
// GET /api/pages-proxy   (role today: admin)   src/Pages/Proxy/ProxyEndpoints.cs:20
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadPagesProxy : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT /api/pages-proxy   (role today: admin)   src/Pages/Proxy/ProxyEndpoints.cs:22
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdatePagesProxy : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/pages-proxy/test   (role today: admin)   src/Pages/Proxy/ProxyEndpoints.cs:41
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WritePagesProxyTest : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/sites   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:35
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSites : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/sites{id:guid}   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:37
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSitesIdGuid : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:40
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSites : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PATCH /api/sites{id:guid}   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:49
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuid : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// DELETE /api/sites{id:guid}   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:59
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class DeleteSitesIdGuid : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/pages-settings   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:69
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadPagesSettings : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT /api/pages-settings   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:74
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdatePagesSettings : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites{id:guid}/publish   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:92
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuidPublish : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites{id:guid}/unpublish   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:99
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuidUnpublish : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites{id:guid}/preview   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:107
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuidPreview : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/sites{id:guid}/route   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:118
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSitesIdGuidRoute : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites{id:guid}/route/ask   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:122
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuidRouteAsk : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites{id:guid}/route/check   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:134
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuidRouteCheck : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/sites{id:guid}/files   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:142
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSitesIdGuidFiles : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// GET /api/sites{id:guid}/files/{**path}   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:146
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class ReadSitesIdGuidFile : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Read, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// PUT /api/sites{id:guid}/files/{**path}   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:156
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class UpdateSitesIdGuidFile : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// DELETE /api/sites{id:guid}/files/{**path}   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:164
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class DeleteSitesIdGuidFile : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

```csharp
// POST /api/sites{id:guid}/move   (role today: admin)   src/Pages/Sites/SiteEndpoints.cs:171
// a JSON door for a caller that is not a page: only when one exists (design 2); a page calls the service directly
public sealed class WriteSitesIdGuidMove : Service<TODO, TODO>
{
    public override ServiceInfo Info => new(Op.Write, "TODO.permission");     // the permission the role above maps to
    protected override async ValueTask<Result<TODO>> Run(Call<TODO> c) { /* the endpoint's body: the SQL moves as it is */ }
}
```

## Pages to page classes

No `router({ '/path': page })` table found in the scripts of wwwroot. Pages of the app by file:

- `src/Pages/wwwroot/app.js`: one page class for each page this file builds
- `src/Pages/wwwroot/sw.js`: one page class for each page this file builds

The base has pages of its own for the door, the account, devices, people, settings and connections: the cards of the 0.x settings page (`appearanceCard`, `securityCard`, `devicesCard`, `peopleCard`, `hubCard`) are not rewritten.

## Texts

Keys that changed (a key of a Texts file is lower case; search the new pages and the old scripts for the old names):

- `files.deleteText` -> `files.delete_text`
- `files.deleteTitle` -> `files.delete_title`
- `files.field.pathHint` -> `files.field.path_hint`
- `files.uploadFolder` -> `files.upload_folder`
- `settings.domainHint` -> `settings.domain_hint`
- `settings.hostInvalid` -> `settings.host_invalid`
- `settings.previewHost` -> `settings.preview_host`
- `settings.previewHostHint` -> `settings.preview_host_hint`
- `settings.proxy.enabledHint` -> `settings.proxy.enabled_hint`
- `settings.proxy.keyHint` -> `settings.proxy.key_hint`
- `settings.proxy.keyKept` -> `settings.proxy.key_kept`
- `settings.proxy.testOk` -> `settings.proxy.test_ok`
- `settings.proxy.testSaveFirst` -> `settings.proxy.test_save_first`
- `settings.proxy.urlHint` -> `settings.proxy.url_hint`
- `settings.sitesTarget` -> `settings.sites_target`
- `settings.sitesTargetHint` -> `settings.sites_target_hint`
- `sites.byHand` -> `sites.by_hand`
- `sites.byHandPortHint` -> `sites.by_hand_port_hint`
- `sites.byHandRoute` -> `sites.by_hand_route`
- `sites.byHandTarget` -> `sites.by_hand_target`
- `sites.deleteText` -> `sites.delete_text`
- `sites.deleteTitle` -> `sites.delete_title`
- `sites.draftText` -> `sites.draft_text`
- `sites.externalHint` -> `sites.external_hint`
- `sites.fallbackHint` -> `sites.fallback_hint`
- `sites.field.nameHint` -> `sites.field.name_hint`
- `sites.noDomain` -> `sites.no_domain`
- `sites.nowDraft` -> `sites.now_draft`
- `sites.nowPublished` -> `sites.now_published`
- `sites.previewBlocked` -> `sites.preview_blocked`
- `sites.previewNone` -> `sites.preview_none`
- `sites.publishedText` -> `sites.published_text`
- `sites.route.askFirst` -> `sites.route.ask_first`
- `sites.route.askFirstText` -> `sites.route.ask_first_text`
- `sites.route.certUntil` -> `sites.route.cert_until`
- `sites.route.trouble.unreachableNever` -> `sites.route.trouble.unreachable_never`

Lines that could not be converted (write them into both files by hand):

- `de.js:2: export default {`
- `de.js:144: };`
- `en.js:2: export default {`
- `en.js:144: };`

## Own colours, inline sizes and script tricks

A page of 1.0 takes its colours from the tokens, its sizes from classes, and has no inline style (SEC-02). Each hit needs a decision: a token, a class, or gone.

### Own colours (hex, rgb, hsl)

None.

### Inline sizes and styles (in scripts and pages; the sizes in app.css become page styles, step 4)

None.

### Script tricks (markup from text, timers, storage, eval)

3 hit(s):

- `src/Pages/wwwroot/app.js:204:      setTimeout(async () => { try { route = await api('GET', routeUrl); render(); } catch { /* the next look tries again */ } }, 1500);`
- `src/Pages/wwwroot/app.js:257:        if (routePending(route)) setTimeout(tick, 5000); else watching = false;`
- `src/Pages/wwwroot/app.js:259:      setTimeout(tick, 3000);`

## Tests

Tests that ask a 0.x address (they ask the new services and pages instead):

- `tests/Pages.Tests/FakeProxy.cs:18:    public const string Door = "/api/apps/v1";`
- `tests/Pages.Tests/PipelineTests.cs:75:        var begin = await Send(HttpMethod.Post, "/api/setup/begin", new { code = Setup, user = "tester", passwor`
- `tests/Pages.Tests/PipelineTests.cs:79:        var finish = await Send(HttpMethod.Post, "/api/setup/finish", new { code = Setup, user = "tester", totp `
- `tests/Pages.Tests/PipelineTests.cs:115:        var made = await Send(HttpMethod.Post, "/api/sites", new { name }, signedIn: true);`
- `tests/Pages.Tests/PipelineTests.cs:118:        var put = await Send(HttpMethod.Put, $"/api/sites/{id}/files/index.html", raw: Encoding.UTF8.GetBytes(h`
- `tests/Pages.Tests/PipelineTests.cs:126:        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain `
- `tests/Pages.Tests/PipelineTests.cs:128:        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/sites/{id}/publish", signedIn: true`
- `tests/Pages.Tests/PipelineTests.cs:129:        Assert.False((await Json(await Send(HttpMethod.Get, $"/api/sites/{id}", signedIn: true))).GetProperty("`
- `tests/Pages.Tests/PipelineTests.cs:131:        var patched = await Send(HttpMethod.Patch, $"/api/sites/{id}", new { fallbackIndex = true }, signedIn: `
- `tests/Pages.Tests/PipelineTests.cs:134:        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/sites/{id}", signedIn: true))).GetProperty("f`
- `tests/Pages.Tests/PipelineTests.cs:140:        await Send(HttpMethod.Patch, $"/api/sites/{id}", new { external = true }, signedIn: true);`
- `tests/Pages.Tests/PipelineTests.cs:141:        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/sites/{id}", signedIn: true))).GetProperty("f`
- `tests/Pages.Tests/PipelineTests.cs:147:        var settings = await Send(HttpMethod.Put, "/api/pages-settings", new { domain = "example.com", previewH`
- `tests/Pages.Tests/PipelineTests.cs:151:        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/sites/{blog}/publish", signedIn: tr`
- `tests/Pages.Tests/PipelineTests.cs:164:        foreach (var path in new[] { "/api/health", "/api/sites", "/base/base.css", "/index.html", "/" })`
- `tests/Pages.Tests/PipelineTests.cs:171:        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Send(HttpMethod.Post, "/api/sites", new { name = "`
- `tests/Pages.Tests/PipelineTests.cs:172:        var sites = await Send(HttpMethod.Get, "/api/sites", host: "blog.example.com", port: 8081, signedIn: tr`
- `tests/Pages.Tests/PipelineTests.cs:176:        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/health")).StatusCode);`
- `tests/Pages.Tests/PipelineTests.cs:177:        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/sites")).StatusCode);`
- `tests/Pages.Tests/PipelineTests.cs:184:        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/health", port: 9999)).StatusCod`
- `tests/Pages.Tests/PipelineTests.cs:190:        var link = await Send(HttpMethod.Post, $"/api/sites/{secret}/preview", signedIn: true);`
- `tests/Pages.Tests/PipelineTests.cs:213:        var route = await Json(await Send(HttpMethod.Get, $"/api/sites/{blog}/route", signedIn: true));`
- `tests/Pages.Tests/PipelineTests.cs:216:        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain `
- `tests/Pages.Tests/PipelineTests.cs:217:        Assert.Equal("server.example.com:8091", (await Json(await Send(HttpMethod.Get, $"/api/sites/{blog}/rout`
- `tests/Pages.Tests/PipelineTests.cs:218:        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, "/api/pages-settings", new { domain`
- `tests/Pages.Tests/PipelineTests.cs:221:        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"/api/sites/{blog}/unpublish", signedIn: `
- `tests/Pages.Tests/PipelineTests.cs:231:            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/api/sites/{id}/files/{bad}",`
- `tests/Pages.Tests/PipelineTests.cs:232:        var big = await Send(HttpMethod.Put, $"/api/sites/{id}/files/big.bin", raw: new byte[51 * 1024 * 1024],`
- `tests/Pages.Tests/PipelineTests.cs:235:        foreach (var (m, u) in new[] { (HttpMethod.Get, "/api/sites"), (HttpMethod.Get, $"/api/sites/{id}/files`
- `tests/Pages.Tests/PipelineTests.cs:238:        var read = await Send(HttpMethod.Get, $"/api/sites/{id}/files/index.html", signedIn: true);`

## What check-app.sh says now

Findings are what is left of the old layout; the file rules of 1.0 apply (the new rules are hints until the owner decides them).

```
Rules
  OPS-02   docker-compose.yml is not minimal: cap_add on init (user, rights, health check and start command belong in the image)
  OPS-02   docker-compose.yml is not minimal: user on init (user, rights, health check and start command belong in the image)
  OPS-02   docker-compose.yml is not minimal: entrypoint on init (user, rights, health check and start command belong in the image)
  OPS-02   docker-compose.yml is not minimal: security_opt on init (hardening keys are only for a service marked # sidecar: <reason>; the app may carry one group_add when the mark says "app joins group <gid>")
  OPS-02   docker-compose.yml is not minimal: cap_drop on init (hardening keys are only for a service marked # sidecar: <reason>; the app may carry one group_add when the mark says "app joins group <gid>")
  OPS-02   docker-compose.yml is not minimal: healthcheck on db (user, rights, health check and start command belong in the image)
  OPS-02   docker-compose.yml is not minimal: healthcheck on app (user, rights, health check and start command belong in the image)
  OPS-02   docker-compose.yml is not minimal: security_opt on app (hardening keys are only for a service marked # sidecar: <reason>; the app may carry one group_add when the mark says "app joins group <gid>")
  OPS-02   docker-compose.yml is not minimal: cap_drop on app (hardening keys are only for a service marked # sidecar: <reason>; the app may carry one group_add when the mark says "app joins group <gid>")
  OPS-02   docker-compose.yml is not minimal: read_only on app (hardening keys are only for a service marked # sidecar: <reason>; the app may carry one group_add when the mark says "app joins group <gid>")
  OPS-02   docker-compose.yml is not minimal: tmpfs on app (hardening keys are only for a service marked # sidecar: <reason>; the app may carry one group_add when the mark says "app joins group <gid>")
  OPS-01   the database publishes a port: never, not for a test either
  hint OPS-02: since base 0.4.12 a NEW stack needs no BASE_DB and no TZ (the app finds the service db with the image defaults). An existing database keeps the user it was made with: keep BASE_DB there, TZ can go.
  CODE-07  src/Pages/wwwroot/app.js is a leftover of 0.x (pages are C# now; remove it when the move is done)
  CODE-07  src/Pages/wwwroot/i18n is a leftover of 0.x (pages are C# now; remove it when the move is done)
  CODE-07  src/Pages/wwwroot/index.html is a leftover of 0.x (pages are C# now; remove it when the move is done)
  WARN SVC-01 src/Pages/Proxy/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/Pages/Serving/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/Pages/Sites/ is not a layer folder (the layers are Data, Logic, Service, Pages, Components, Texts, Migrations, Assets, and wwwroot for static files; Integrations and Workers when needed)
  WARN SVC-01 src/Pages/Program.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/Pages/Proxy/HttpProxyClient.cs uses an HTTP client: code that talks to another system lives in Integrations/
  WARN SVC-01 src/Pages/Proxy/RouteJob.cs is a background job: work without a request lives in Workers/
  CODE-05  src/Pages/Proxy/HttpProxyClient.cs:135 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  CODE-05  src/Pages/Serving/HubFraming.cs:19,22 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  CODE-05  src/Pages/Serving/SiteDirectory.cs:44,48,61,68 reads the system clock (DateTime.Now/UtcNow, DateTimeOffset.Now/UtcNow); take it from the TimeProvider
  OPS-04   Dockerfile has no HEALTHCHECK (the container asks /api/health)
  hint DOC-04: README.md has no screenshot yet (docs/screenshots/, made-up data)

6 layout warning(s): they do not fail now; with base 1.2 they are findings (docs/GUIDE.md, the layout of an app).
19 finding(s).
```
