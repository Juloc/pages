using Pages.Sites;

namespace Pages.Tests;

public class SiteNameTests
{
    private static readonly string[] None = [];

    [Theory]
    [InlineData("blog", "blog")]
    [InlineData("  Blog  ", "blog")]
    [InlineData("my-site-2", "my-site-2")]
    [InlineData("a", "a")]
    [InlineData("2024", "2024")]
    public void Good_names_are_normalised(string raw, string expected) => Assert.Equal(expected, SiteNames.Check(raw, None, out _));

    [Theory]
    [InlineData(null, "required")]
    [InlineData("", "required")]
    [InlineData("   ", "required")]
    [InlineData("-blog", "invalid")]
    [InlineData("blog-", "invalid")]
    [InlineData("my_site", "invalid")]
    [InlineData("my.site", "invalid")]
    [InlineData("my site", "invalid")]
    [InlineData("my/site", "invalid")]
    [InlineData("blög", "invalid")]
    [InlineData("bl\0og", "invalid")]
    public void Bad_names_are_refused_with_a_code(string? raw, string code)
    {
        var name = SiteNames.Check(raw, None, out var got);
        Assert.Null(name);
        Assert.Equal(code, got);
    }

    [Fact]
    public void Forty_letters_pass_forty_one_do_not()
    {
        Assert.NotNull(SiteNames.Check(new string('a', 40), None, out _));
        Assert.Null(SiteNames.Check(new string('a', 41), None, out var code));
        Assert.Equal("too_long", code);
    }

    [Theory]
    [InlineData("www")]
    [InlineData("WWW")]
    [InlineData("pages")]
    [InlineData("mta-sts")]
    [InlineData("autoconfig")]
    public void Reserved_names_are_refused(string raw)
    {
        Assert.Null(SiteNames.Check(raw, SiteNames.DefaultRefused, out var code));
        Assert.Equal("name_refused", code);
    }

    [Fact]
    public void Names_of_the_setting_are_refused_too() =>
        Assert.Null(SiteNames.Check("secret", ["secret"], out _));

    [Fact]
    public void The_default_list_is_generic_and_names_no_app_of_the_family() =>
        Assert.All(new[] { "caddy", "julos", "arr", "notes", "drive", "photos", "finance", "hub", "os" }, n => Assert.DoesNotContain(n, SiteNames.DefaultRefused));

    [Theory]
    [InlineData("Mein Kochbuch!", "mein-kochbuch")]
    [InlineData("  Über uns  ", "ueber-uns")]
    [InlineData("Größe & Maß", "groesse-mass")]
    [InlineData("Schön_Blög", "schoen-bloeg")]
    [InlineData("café", "cafe")]
    [InlineData("my.site/2", "my-site-2")]
    [InlineData("---a---b---", "a-b")]
    [InlineData("!!!", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void A_wrong_name_gets_a_cleaned_suggestion(string? raw, string expected) => Assert.Equal(expected, SiteNames.Suggest(raw));

    [Fact]
    public void A_suggestion_is_never_longer_than_a_name_may_be_and_is_itself_a_good_name()
    {
        var suggested = SiteNames.Suggest(new string('a', 39) + " b c");
        Assert.True(suggested.Length <= SiteNames.MaxLength);
        Assert.Equal(suggested, SiteNames.Check(suggested, None, out _));
    }
}
