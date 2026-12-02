using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

// What the pull request lists share for refreshing: the refresh item, the cache description and the background loading of details.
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

    // Reviews, checks and mergeable state need several API calls per pull request, so they are loaded after the list is shown
    // and only for the pull requests the user created, is assigned to or has to review. onLoaded runs when new details were saved.
    public static void LoadDetailsInBackground(
        IReadOnlyList<GitHubPullRequestEntity> pullRequests,
        IGitHubService gitHub,
        IGitHubCacheService cache,
        string user,
        Action onLoaded,
        ILogger logger)
    {
        if (!PullRequestDetailsLoader.HasPending(pullRequests, user, gitHub.Configuration?.ReviewTopics))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (await PullRequestDetailsLoader.LoadAsync(gitHub, cache, user))
                {
                    onLoaded();
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to load pull request details");
            }
        });
    }
}
