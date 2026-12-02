using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Fetches the open pull requests repository by repository and saves each repository's pull requests as soon as they
// arrive, so pages can show them while the rest is still loading.
public static class PullRequestSync
{
    private static readonly SyncRunner Runner = new();

    public static bool IsRunning => Runner.IsRunning;

    // For example "Loading pull requests: 12 found, 5 of 40 repositories checked"; empty when nothing is running
    public static string Progress => Runner.Progress;

    public static bool HasCompleted => Runner.HasCompleted;

    public static void ResetCompleted() => Runner.ResetCompleted();

    // Makes subscribed pages rebuild, for example after the cache was cleared
    public static void Notify() => Runner.Notify();

    public static void Subscribe<T>(T owner, Action<T> handler) where T : class => Runner.Subscribe(owner, handler);

    // With refresh, existing pull requests lose their review and check data so it is loaded again, and cached pull requests
    // that no longer exist remain visible until the sync has completely finished. Returns the number of pull requests fetched.
    public static Task<int> Start(IGitHubService gitHub, IGitHubCacheService cache, string user, bool refresh, ILogger logger) =>
        Runner.Start("Finding repositories...", () => RunAsync(gitHub, cache, user, refresh, logger), logger);

    private static async Task<int> RunAsync(IGitHubService gitHub, IGitHubCacheService cache, string user, bool refresh, ILogger logger)
    {
        if (refresh)
        {
            PullRequestDetailsLoader.ResetAttempts();
        }

        // The repositories come from the cache; looking them up on GitHub (organization, teams, every page) is the slow part.
        // Refresh Remote Repositories updates that list.
        var cachedRepositories = await cache.GetCachedRepositoriesAsync(user);
        if (cachedRepositories.Count == 0)
        {
            logger.LogInformation("No cached repositories - loading them before the pull requests");
            await RepositorySync.Start(gitHub, cache, user, logger);
            cachedRepositories = await cache.GetCachedRepositoriesAsync(user);
        }

        if (cachedRepositories.Count == 0)
        {
            logger.LogWarning("No repositories found, so there are no pull requests to load");
            return 0;
        }

        var repositories = cachedRepositories.Select(r => (r.Id, r.FullName)).ToList();

        int fetched = 0;
        var started = DateTime.UtcNow;
        bool complete = await gitHub.StreamPullRequestsAsync(repositories, async (batch, done, total) =>
        {
            fetched += batch.Count;
            Runner.SetProgress($"Loading pull requests: {fetched} found, {done} of {total} repositories checked");

            if (batch.Count > 0)
            {
                await cache.SavePullRequestsAsync(batch, user, resetDetails: refresh);
                Runner.Notify();
            }
        });

        // Pull requests that weren't seen again are closed or merged, but only when every repository was read
        if (complete)
        {
            await cache.RemovePullRequestsNotFetchedSinceAsync(user, started);
        }
        else
        {
            logger.LogWarning("Some repositories couldn't be read, so cached pull requests were not cleaned up");
        }

        return fetched;
    }
}
