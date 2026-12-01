using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

public static class PullRequestCacheExtensions
{
    // Fetches the open pull requests and stores them in the cache. Reviews, checks and the like are loaded later by PullRequestDetailsLoader.
    // Joins a sync that is already running instead of starting a second one.
    public static Task<int> FetchAndCachePullRequestsAsync(this IGitHubService gitHub, IGitHubCacheService cache, string userName, ILogger logger) =>
        PullRequestSync.Start(gitHub, cache, userName, refresh: false, logger);
}
