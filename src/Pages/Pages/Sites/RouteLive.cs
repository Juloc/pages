namespace Pages.Sites;

/// <summary>The names of the live region of the route state: the stream the page listens to, the topic on it, and the region's name. The route job publishes after it wrote a state (Workers/RouteJob).</summary>
public static class RouteLive
{
    public const string Stream = "/api/live/pages", Topic = "pages.route", Region = "route";
}
