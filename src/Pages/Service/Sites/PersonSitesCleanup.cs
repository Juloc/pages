using Base.Accounts;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Pages.Sites;

/// <summary>
/// V-3: the sites of a person are cleaned up when the person is deleted. The base's hook with no choices is asked only through <see cref="VetoAsync"/>, which runs before the delete (<c>OnDeletedAsync</c> is called only for a hook with choices, and by then the rows,
/// which go with the person, are gone and with them the names of the routes). So the clean-up is done here, through the one delete path of a site (<see cref="SiteStore.DeleteAsync"/>: row, folder, route removal queued); it never vetoes. If the delete of the person
/// is refused afterwards (a later check), the sites are already gone; the base names no later point that still knows the person's sites.
/// </summary>
public sealed class PersonSitesCleanup(SiteStore sites, ILogger<PersonSitesCleanup> log) : IPersonDeleting
{
    public IReadOnlyList<PersonDeleteChoice> Choices(Guid personId) => [];

    public async ValueTask<string?> VetoAsync(Guid personId, Caller admin, CancellationToken ct)
    {
        foreach (var id in await sites.IdsOfAsync(personId, ct))
            await sites.DeleteAsync(personId, id, ct);
        log.LogInformation("The sites of a person that is being deleted were removed.");
        return null;
    }

    public Task OnDeletedAsync(Guid personId, string chosenKey, CancellationToken ct) => Task.CompletedTask;
}
