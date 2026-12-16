using Base.Core;
using Base.Service;
using Pages.Proxy;

namespace Pages.Sites;

/// <summary>What a path of a site is: a file, a folder (some file lies below it) or nothing.</summary>
public enum PathKind { None, File, Folder }

/// <summary>
/// Tells whether a path of the person's own site is a file, a folder or nothing, in one query (the exact path, else any path below it). A path that is empty or no path of a site is nothing;
/// a site that is not the person's own is not found (DATA-03). The dialogs of the file actions ask it before they show their question (review U-15).
/// </summary>
[NoTool("a page's own step: it stays a button of the page, a model has the three site tools only")]
public sealed class ReadSitePathKind : Service<SitePath, PathKind>
{
    public override ServiceInfo Info => new(Op.Read, PagesHost.Perm.SitesRead);

    private const string Sql =
        """
        select case
                 when exists (select 1 from site_files f where f.site_id = s.id and f.path = $3) then 'file'
                 when exists (select 1 from site_files f where f.site_id = s.id and f.path like $4 escape '\') then 'folder'
                 else 'none'
               end
        from sites s where s.user_id = $1 and s.id = $2
        """;

    protected override async ValueTask<Result<PathKind>> Run(Call<SitePath> c)
    {
        var clean = SitePaths.Normalize(c.In.Path) ?? "";
        var like = clean.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "/%";
        var rows = await c.Sql.QueryAsync(Sql, r => r.GetString(0), c.Ct, c.UserId, c.In.Id, clean, like);
        if (rows.Count == 0) return Error.NotFound();
        return clean.Length == 0 ? PathKind.None : rows[0] switch { "file" => PathKind.File, "folder" => PathKind.Folder, _ => PathKind.None };
    }
}
