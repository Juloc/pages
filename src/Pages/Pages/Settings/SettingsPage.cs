using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Pages;
using Pages.Proxy;
using Pages.Sites;

namespace Pages.Settings;

/// <summary>
/// The settings (<c>/settings</c>, the place at the foot of the menu): the base's appearance card for every signed-in person, and for those who hold <c>settings.write</c> the app's own cards: the domain, the preview host and the sites target, and the
/// proxy app (address and switch, the key, a test). Each card is a form with its own id that posts here; <c>do</c> says which. The key is a card of its own because changing it is a step-up (AUTH-15): one proof covers exactly the key, and the key is typed
/// again when the post is run again after the proof (a secret is never kept by the page). The key is never written into a page: only that there is one and its visible id.
/// Two service calls (the settings, the proxy settings): both are <c>Execute</c> services around the old stores (see docs/DECISIONS.md).
/// </summary>
[Page("/settings", Permissions.Session, MaxBody = 16 * 1024)]
[Budget(Calls = 2, Trips = 4)]     // the two settings services run the stores of 0.x with their own connections (fconns)
public sealed class SettingsPage(ReadPagesSettings readSites, ReadProxySettings readProxy, UpdatePagesSettings updateSites, UpdateProxySettings updateProxy, ChangeProxyKey changeKey, TestProxy test) : Page
{
    private Caller _caller = null!;
    private bool _admin;
    private PagesSettings _sites = new("", "", "");
    private ProxySettingsDto _proxy = new(null, false, false, null, null, null);

    public override async ValueTask Load(PageContext c)
    {
        _caller = c.Caller!;
        _admin = c.Allows(PagesHost.Perm.SettingsWrite);
        if (!_admin) return;
        var sites = await c.Run(readSites, default);
        if (!sites.Ok) { c.Fail(sites.Error!); return; }
        var proxy = await c.Run(readProxy, default);
        if (!proxy.Ok) { c.Fail(proxy.Error!); return; }
        (_sites, _proxy) = (sites.Value, proxy.Value);
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        switch (form.Get("do"))
        {
            case "sites":
            {
                var r = await c.Run(updateSites, new PagesSettings(form.Get("domain"), form.Get("previewHost"), form.Get("sitesTarget")));
                return r.Ok ? PageResult.Redirect("/settings", "hint.saved") : Answer.Of(r.Error!);
            }
            case "proxy":
            {
                var r = await c.Run(updateProxy, new ProxySettingsRequest(form.Get("url"), form.Get("enabled") == "1"));
                return r.Ok ? PageResult.Redirect("/settings", "hint.saved") : Answer.Of(r.Error!);
            }
            case "test":
            {
                var r = await c.Run(test, default);
                return r.Ok ? PageResult.Redirect("/settings", "hint.proxy_test", [("used", r.Value.Used), ("max", r.Value.Max)]) : Answer.Of(r.Error!);
            }
            case "key":
            {
                var r = await c.Run(changeKey, new ProxyKeyRequest(form.Get("key")));
                return r.Ok ? PageResult.Redirect("/settings", "hint.proxy_key") : Answer.Of(r.Error!);
            }
            default: return PageResult.Fail(Error.Invalid("invalid", "Unknown action."));
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("columns");
        page.Add(AppearanceCard.For(_caller, Form, "/settings"));
        if (!_admin) return;
        page.Add(new Card("settings.sites",
            new Form("/settings",
                new HiddenField("do", "sites"),
                new FormControl("domain", "settings.domain", Form, maxLength: 200, start: _sites.Domain ?? "").Raw().Hints("off").Hint("settings.domain_hint"),
                new FormControl("sitesTarget", "settings.sites_target", Form, maxLength: 200, start: _sites.SitesTarget ?? "").Raw().Hints("off").Hint("settings.sites_target_hint"),
                new FormControl("previewHost", "settings.preview_host", Form, maxLength: 200, start: _sites.PreviewHost ?? "").Raw().Hints("off").Hint("settings.preview_host_hint"),
                new El(Tag.Div, new Button("common.save", ButtonKind.Primary) { IconName = Ic.Check }).Class("form-actions")) { Id = "sites" }));
        var trouble = _proxy.Trouble is { } t ? (IComponent)new Notice("warn", new T(t switch { "key" => "settings.proxy.trouble.key", "busy" => "settings.proxy.trouble.busy", _ => "settings.proxy.trouble.unreachable" })) : new El(Tag.Div);
        page.Add(new Card("settings.proxy.title",
            new El(Tag.P, new T("settings.proxy.intro")).Class("muted"),
            trouble,
            new Form("/settings",
                new HiddenField("do", "proxy"),
                new FormControl("url", "settings.proxy.url", Form, maxLength: 200, start: _proxy.Url ?? "").Raw().Hints("off").PlaceholderValue("http://").Hint("settings.proxy.url_hint"),
                new El(Tag.P, new T("settings.proxy.url_key_note")).Class("muted"),
                new FormSwitch("enabled", "settings.proxy.enabled", Form, _proxy.Enabled, "settings.proxy.enabled_hint"),
                // "Test" stands in the same row as "Save" but sends the form "test" below (form="test"), so the two buttons line up
                new El(Tag.Div, new Button("settings.proxy.test", ButtonKind.Tonal) { IconName = Ic.Refresh, FormId = "test" }, new Button("common.save", ButtonKind.Primary) { IconName = Ic.Check }).Class("form-actions")) { Id = "proxy" },
            // "Test" asks the proxy with what is SAVED (so it is a form of its own, and its failure stands at it); its button is in the row above
            new Form("/settings", new HiddenField("do", "test")) { Id = "test", Layout = "" },
            new Form("/settings",
                new HiddenField("do", "key"),
                new FormControl("key", "settings.proxy.key", Form, ControlKind.Password, maxLength: 300).Raw().Hints("off").Hint(_proxy.KeySet ? "settings.proxy.key_hint_set" : "settings.proxy.key_hint"),
                _proxy.KeySet ? new El(Tag.P, new Say("settings.proxy.key_kept", ("id", _proxy.KeyId ?? ""))).Class("muted") : new El(Tag.Div),
                new El(Tag.Div, new Button("settings.proxy.key_save", ButtonKind.Tonal) { IconName = Ic.Key }).Class("form-actions")) { Id = "key", Confirms = "pages.proxy_key" }));
    }
}
