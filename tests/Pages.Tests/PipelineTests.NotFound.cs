using System.Net;
using System.Text;
using Pages.Sites;

namespace Pages.Tests;

/// <summary>A site's own 404 page: the sites port, the tab "address" and the tool <c>read_site</c>.</summary>
public sealed partial class PipelineTests
{
    private async Task Put404(Guid id) => Ok(await Run(Svc<SaveSiteFile>(), new SiteFileWrite(id, "404.html", new MemoryStream(Encoding.UTF8.GetBytes("<h1>own 404</h1>")), null)));

    [Fact]
    public async Task The_own_404_page_answers_on_the_sites_port_and_the_address_tab_and_the_tool_say_that_there_is_one()
    {
        var id = await MakeSite("blog", "<h1>start</h1>");
        await Publish(id);
        var token = await TokenOf(_admin);
        Assert.False((await Answered(token, "read_site", new { id })).GetProperty("site").GetProperty("ownNotFoundPage").GetBoolean());
        Assert.Contains("upload a file named 404.html", await Text(await Page($"/sites/{id:D}/address")));

        await Put404(id);
        var served = await Http("/nope", "blog.example.com", 8081);
        Assert.Equal(HttpStatusCode.NotFound, served.StatusCode);
        Assert.Equal("<h1>own 404</h1>", await Text(served));
        Assert.Equal(HttpStatusCode.NotFound, (await Http("/nope", "blog.example.com", 8081, method: HttpMethod.Head)).StatusCode);
        Assert.Contains("Own page for wrong addresses: 404.html", await Text(await Page($"/sites/{id:D}/address")));
        Assert.True((await Answered(token, "read_site", new { id })).GetProperty("site").GetProperty("ownNotFoundPage").GetBoolean());
    }
}
