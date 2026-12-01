using System;
using GitHubDevOpsLink.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

internal static class PullRequestRefresh
{
    public static string DescribeCache(DateTime? lastFetchTime, bool syncing) =>
        SyncRefresh.DescribeCache(lastFetchTime, syncing, PullRequestSync.Progress, "Loading pull requests...");

    public static IListItem CreateItem(StableItemList list, IGitHubService gitHub, IGitHubCacheService cache, string user, string subtitle, ILogger logger) =>
        SyncRefresh.CreateItem(
            list,
            "Refresh Pull Requests",
            subtitle,
            "pull requests",
            () => PullRequestSync.IsRunning,
            () => PullRequestSync.Start(gitHub, cache, user, refresh: true, logger),
            logger);
}
