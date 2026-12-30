using Base.Accounts;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;
using Pages.Proxy;
using Pages.Serving;
using Pages.Settings;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>What base 2.0.1 gave: the clean-up of a deleted person's sites (V-3) and the refusal of a host that would lock the owner out (S-1).</summary>
public sealed partial class PipelineTests
{
    [Fact]
    public async Task Deleting_a_person_removes_their_sites_their_folders_and_queues_their_routes_and_leaves_the_others()
    {
        await SetUpProxy();
        var (other, _) = await _kit.AddPersonAsync("leaver", "admin");
        var mine = await MakeSite("mine", "<p>mine</p>");
        var theirs = Ok(await Run(Svc<CreateSite>(), new SiteRequest("theirs"), person: other)).Id;
        var theirs2 = Ok(await Run(Svc<CreateSite>(), new SiteRequest("theirs2"), person: other)).Id;
        Ok(await Run(Svc<PublishSite>(), theirs, person: other));
        await Pump();
        Assert.True(_proxy.Routes.ContainsKey("theirs.example.com"));
        var folders = Svc<SiteFolders>();
        Assert.True(Directory.Exists(folders.Of(theirs)));

        Ok(await Run(Svc<DeletePerson>(), new DeletePersonInput(other)));
        await Svc<SiteStore>().ClearLeftoversAsync();          // also waits for the clearing the delete itself started

        Assert.False(Directory.Exists(folders.Of(theirs)));
        Assert.False(Directory.Exists(folders.Of(theirs2)));
        Assert.True(Directory.Exists(folders.Of(mine)));
        Assert.Equal(["theirs.example.com"], await Removals());
        Assert.Equal(["mine"], Ok(await Run(Svc<ReadSites>(), new SitesQuery(null, 30))).Page.Items.Select(s => s.Name).ToArray());
        Assert.Empty(await Svc<SiteStore>().IdsOfAsync(other));
    }

    private sealed class Refuses : IPersonDeleting
    {
        public IReadOnlyList<PersonDeleteChoice> Choices(Guid personId) => [];
        public ValueTask<string?> VetoAsync(Guid personId, Caller admin, CancellationToken ct) => ValueTask.FromResult<string?>("test.no");
        public Task OnDeletedAsync(Guid personId, string chosenKey, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public async Task A_refused_deletion_keeps_the_persons_sites()
    {
        await using var kit = await AppKit.StartAsync(background: false, configure: b => b.Services.AddSingleton<IPersonDeleting, Refuses>());
        var (other, _) = await kit.AddPersonAsync("stays", "admin");
        var store = kit.App.Services.GetRequiredService<SiteStore>();
        var id = (await store.CreateAsync(other, "kept")).Value!.Id;
        using var scope = kit.App.Services.CreateScope();

        var people = scope.ServiceProvider.GetRequiredService<PeopleService>();
        var (admin, _) = await kit.AddPersonAsync("boss", "admin");
        var refused = await people.DeleteAsync(new Caller(admin, "admin", "boss", Caller.DefaultLanguage, Caller.DefaultTheme, null, Guid.Empty, "", false), other, "192.0.2.7");

        Assert.False(refused.Ok);
        Assert.Equal([id], await store.IdsOfAsync(other));
        Assert.True(Directory.Exists(kit.App.Services.GetRequiredService<SiteFolders>().Of(id)));
    }

    [Fact]
    public async Task Blocking_a_person_ends_their_preview_links()
    {
        var (other, _) = await _kit.AddPersonAsync("leaver", "admin");
        var theirs = Ok(await Run(Svc<CreateSite>(), new SiteRequest("theirs"), person: other)).Id;
        var mine = await MakeSite("mine", "<p>mine</p>");
        var previews = Svc<IPreviewStore>();
        var (gone, kept) = (await previews.CreateLinkAsync(theirs, default), await previews.CreateLinkAsync(mine, default));

        Ok(await Run(Svc<BlockPerson>(), new BlockInput(other, true)));

        Assert.Null(await previews.RedeemLinkAsync(gone, default));
        Assert.NotNull(await previews.RedeemLinkAsync(kept, default));
    }

    [Fact]
    public async Task A_domain_or_preview_host_that_is_or_covers_the_host_of_the_app_is_refused()
    {
        async Task<Base.Core.Result<SettingsChange>> Save(string domain, string preview, string? host) =>
            await Run(Svc<UpdatePagesSettings>(), new PagesSettings(domain, preview, ""), host: host);

        var same = await Save("app.example.com", "", "app.example.com");
        Refused(same, "invalid");
        Assert.True(same.Error!.Fields!.ContainsKey("domain"));
        Assert.True((await Save("example.com", "", "app.example.com")).Error!.Fields!.ContainsKey("domain"));       // covers it
        var preview = await Save("sites.example.com", "app.example.com", "app.example.com");
        Assert.True(preview.Error!.Fields!.ContainsKey("previewHost"));
        Assert.True((await Save("sites.example.com", "APP.example.com", "app.example.com")).Error!.Fields!.ContainsKey("previewHost"));

        Ok(await Save("sites.example.com", "preview.example.com", "app.example.com"));                              // a sibling is fine
        Ok(await Save("badexample.com", "", "app.example.com"));                                                    // a suffix of the name is no parent
        Ok(await Save("app.example.com", "", null));                                                                // host unknown (a job): nothing to compare
    }
}
