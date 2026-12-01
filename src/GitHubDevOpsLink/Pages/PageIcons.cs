using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink.Pages;

// Segoe Fluent glyphs shared by the list pages and the dock bands, so a page and its band look alike.
internal static class PageIcons
{
    public static IconInfo Repositories { get; } = new("\uE8F1");

    public static IconInfo PullRequests { get; } = new("\uE8AB");

    public static IconInfo Pipelines { get; } = new("\uE768");

    public static IconInfo ForScope(PullRequestScope scope) => scope switch
    {
        PullRequestScope.CreatedByMe => new IconInfo("\uE70F"),
        PullRequestScope.AssignedToMe => new IconInfo("\uE77B"),
        PullRequestScope.ReviewRequestedFromMe => new IconInfo("\uE8F4"),
        _ => PullRequests
    };
}
