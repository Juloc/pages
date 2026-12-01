# Decisions

Small decisions, one sentence each with its reason (C-11).

- **2026-12-01 The sites port is a second listener branched before the base.** The sites (port 8081) run in their own small pipeline, branched with `MapWhen` on `Connection.LocalPort` only (never on `Host` or another header a client chooses), before `UseBase`; the branch reaches none of the app's pages, services, sessions or cookies, sets its own security headers, and the app's port never answers for a site; agreed with the base chief for base 1.0 (a second app with such a listener makes it a declared part of the base). Named exception: the preview host on the same port reads drafts and its own short `__Host-preview` cookie, never the app's session (ARCHITECTURE.md, "Serving", item 6). Tests: `PipelineTests` (the sites port does not serve the app, the app port answers 421 for site hosts) and `SiteServerTests`.
