using Base.Accounts;
using Base.Core;
using Base.Service;
using Npgsql;
using Pages.Proxy;
using Pages.Serving;

namespace Pages.Sites;

/// <summary>Takes a deleted site out of the bin, as a draft with its files and states (TOOL-06): the person runs it from "what my AI did". Refused when the 30 days are over or another site has the name meanwhile.</summary>
[NoTool("an AI never restores for itself (TOOL-06)")]
public sealed class RestoreSite(SiteStore store, AuditStore audit, TimeProvider time) : Service<AiArchived, None>
{
    public override ServiceInfo Info => new(Op.Write, PagesHost.Perm.SitesWrite);

    protected override async ValueTask<Result<None>> Run(Call<AiArchived> c)
    {
        if (!Guid.TryParse(c.In.Id, out var id)) return Error.NotFound();
        try
        {
            if (!await store.UnarchiveAsync(c.Tx, c.UserId, id, time.GetUtcNow(), c.Ct)) return Error.NotFound();
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Error.Conflict("name_taken", "That name is taken.");
        }
        await audit.AddAsync(c.Caller.Name, "site.restore", c.Client.Address, id.ToString("D"), c.Ct);
        return new None();
    }
}
