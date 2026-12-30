using Base.Accounts;
using Base.Data;

namespace Pages.Sites;

/// <summary>C-32: a preview link or session opens a draft without signing in, so it ends with the access of the site's person (blocked, deleted, ended in the hub). The published sites stay.</summary>
public sealed class PreviewsEnding : IAccessEnding
{
    public async Task EndAsync(SqlTx tx, Guid person, CancellationToken ct) =>
        await tx.ExecAsync("delete from previews where site_id in (select id from sites where user_id = $1)", ct, person);
}
