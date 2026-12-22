using Base.Service;

namespace Pages.Sites;

/// <summary>
/// Who a change of a site's files is from, as its state keeps it: a person on a page, a script with an access token, or an AI through the hub (or a rule of the hub).
/// An AI that uses an access token of its own cannot be told from a script.
/// </summary>
public static class SiteActor
{
    public const string Page = "page", Script = "script", Ai = "ai";

    public static string Of(Caller caller) => caller.Via switch { Via.Browser => Page, Via.Hub or Via.Rule => Ai, _ => Script };
}
