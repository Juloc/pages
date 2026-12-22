namespace Pages.Sites;

/// <summary>Where the files of the sites live on disk: <c>&lt;root&gt;/&lt;site id&gt;/…</c>. The id is the folder, so a rename moves nothing.</summary>
public sealed class SiteFolders(string root)
{
    public const string TemplateFile = "index.html";

    /// <summary>The start page in the language of the person who makes the site: German for <c>de</c>, English otherwise (P-09).</summary>
    public static string TemplateFor(string? language) => language == "de" ? Page("de", "Hier entsteht etwas") : Page("en", "Something is coming here");

    private static string Page(string lang, string text) =>
        $$"""
        <!doctype html>
        <html lang="{{lang}}">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{text}}</title>
        <style>
        html { color-scheme: light dark; }
        body { font: 1.1rem/1.6 system-ui, sans-serif; display: grid; place-items: center; min-height: 100vh; margin: 0; text-align: center; }
        main { padding: 1.5rem; }
        </style>
        </head>
        <body>
        <main>
        <h1>{{text}}</h1>
        </main>
        </body>
        </html>
        """;

    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>Where the start-up repair puts what it does not know (<c>&lt;root&gt;-quarantine</c>, beside the root, so on the same disk and never served). It is never emptied by the app.</summary>
    public string Quarantine => Root + "-quarantine";

    /// <summary>Where the old contents of the states of the sites are kept (<c>&lt;root&gt;-versions</c>, beside the root, never served): one file per SHA-256 under <c>&lt;xx&gt;/&lt;sha256&gt;</c>.</summary>
    public string Versions => Root + "-versions";

    /// <summary>The folder of a site. Only ever built from a <see cref="Guid"/>, never from text of a person.</summary>
    public string Of(Guid siteId) => Path.Combine(Root, siteId.ToString("N"));

    /// <summary>Makes the folder with the start template; returns the template file's facts for the index.</summary>
    public (long Bytes, byte[] Sha256) CreateFromTemplate(Guid siteId, string? language = null)
    {
        var dir = Of(siteId);
        Directory.CreateDirectory(dir);
        var bytes = System.Text.Encoding.UTF8.GetBytes(TemplateFor(language));
        File.WriteAllBytes(Path.Combine(dir, TemplateFile), bytes);
        return (bytes.Length, System.Security.Cryptography.SHA256.HashData(bytes));
    }

    public void Delete(Guid siteId)
    {
        var dir = Of(siteId);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }
}
