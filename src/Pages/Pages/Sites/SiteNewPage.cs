using Base.Ui;

namespace Pages.Sites;

/// <summary>"New site" as a dialog page (DIALOG-01): the name, sent by the browser itself. A name that is wrong, refused or taken is shown at the form (FORM-02); a good one makes the site and leads to it.</summary>
[Page("/sites/new", PagesHost.Perm.SitesWrite, MaxBody = 4096)]
public sealed class SiteNewPage(CreateSite create) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(create, new SiteRequest(form.Get("name"), null, null, BrowserLanguage(c)));
        return result.Ok ? PageResult.Redirect("/sites/" + result.Value.Id.ToString("D"), "hint.site_added") : Answer.Of(result.Error!);
    }

    /// <summary>The language the browser asks for first (<c>Accept-Language</c>, highest weight): <c>en</c> or <c>de</c>; German, the default of the family, when it says nothing known.</summary>
    internal static string BrowserLanguage(PageContext c)
    {
        string? best = null;
        var bestWeight = 0.0;
        foreach (var part in ((string?)c.Request.Headers.AcceptLanguage ?? "").Split(','))
        {
            var pieces = part.Split(';', 2, StringSplitOptions.TrimEntries);
            var tag = pieces[0].Split('-')[0].ToLowerInvariant();
            var weight = 1.0;
            if (pieces.Length == 2 && pieces[1].StartsWith("q=", StringComparison.Ordinal) && !double.TryParse(pieces[1][2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out weight)) weight = 0;
            if (tag is "de" or "en" && weight > bestWeight) { best = tag; bestWeight = weight; }
        }
        return best ?? "de";
    }

    public override void Define(PageBody page) => page.Title("sites.new").AddDialog(NameDialog.Of("sites.new", "/sites/new", "/", Form, "sites.add", ""));
}

/// <summary>What a post answers to an error: wrong fields show the form again with each named, anything else that is the person's to fix (a taken name) shows at the top of the form, a missing site fails.</summary>
internal static class Answer
{
    public static PageResult Of(Base.Core.Error error) =>
        error.Fields is { Count: > 0 } ? PageResult.ShowAgain(error) : error.Kind is Base.Core.ErrorKind.Conflict or Base.Core.ErrorKind.Invalid ? PageResult.Again(error) : PageResult.Fail(error);
}
