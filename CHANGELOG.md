# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## 0.1.1

- The hand instruction for a route named the port inside the container (8081). A new setting "Sites target" (where the proxy reaches the sites port, for example the port the stack publishes) is shown instead; without it the text says that 8081 is the port inside the container.

## 0.1.0

The first release: enough to serve small static sites, with the route added by hand in the proxy.

- Sites and files: create, rename, delete; upload files and folders, a small text editor, limits (50 MB per file, 200 MB and 2000 files per site).
- The sites port: each published site under its own host name, strict headers, one 404 for drafts and unknown names.
- Publish and take back; a preview of drafts on a preview host of its own.
- Sign-in through the hub next to the own form, `/api/about`, opens inside the hub's window.
- Not yet: the automatic route through the proxy app (milestone 3); until then the app shows which route to add by hand.
- Made from base 0.3.4 with `new-app.sh`.
