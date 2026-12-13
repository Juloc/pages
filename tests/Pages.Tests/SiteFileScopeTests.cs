using Microsoft.Extensions.DependencyInjection;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>The file store is scoped by the person in every statement (DATA-03): another person's id finds and changes nothing. Needs BASE_TEST_DB.</summary>
public sealed class SiteFileScopeTests : IAsyncLifetime
{
    private AppKit _kit = null!;
    private Guid _owner, _other, _site;

    private T Svc<T>() where T : notnull => _kit.App.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        _kit = await AppKit.StartAsync(background: false);
        _owner = (await _kit.AddPersonAsync("owner", "admin")).Id;
        _other = (await _kit.AddPersonAsync("stranger", "admin")).Id;
        _site = (await Svc<SiteStore>().CreateAsync(_owner, "scope-test")).Value!.Id;
    }

    public async ValueTask DisposeAsync() => await _kit.DisposeAsync();

    [Fact]
    public async Task Another_persons_id_finds_and_changes_nothing()
    {
        var store = Svc<SiteFileStore>();
        Assert.Empty(await store.ListAsync(_other, _site));
        Assert.Null(await store.OpenAsync(_other, _site, "index.html"));
        using var body = new MemoryStream([1, 2, 3]);
        Assert.Equal(Base.Core.ErrorKind.NotFound, (await store.WriteAsync(_other, _site, "evil.html", body, 3)).Error!.Kind);
        Assert.False(await store.DeleteAsync(_other, _site, "index.html"));
        Assert.Equal(Base.Core.ErrorKind.NotFound, (await store.MoveAsync(_other, _site, "index.html", "moved.html")).Error!.Kind);
        // the owner still sees the one file, where it was
        Assert.Equal(["index.html"], (await store.ListAsync(_owner, _site)).Select(f => f.Path).ToArray());
        Assert.NotNull(await store.OpenAsync(_owner, _site, "index.html"));
    }
}
