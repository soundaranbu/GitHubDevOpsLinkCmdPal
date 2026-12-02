using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Fetches the repositories in batches and saves each batch as soon as it arrives, so pages can show them while the rest is still loading.
public static class RepositorySync
{
    private static readonly SyncRunner Runner = new();

    public static bool IsRunning => Runner.IsRunning;

    // For example "Loading repositories: 120 found"; empty when nothing is running
    public static string Progress => Runner.Progress;

    public static bool HasCompleted => Runner.HasCompleted;

    public static void ResetCompleted() => Runner.ResetCompleted();

    // Makes subscribed pages rebuild, for example after the cache was cleared
    public static void Notify() => Runner.Notify();

    public static void Subscribe<T>(T owner, Action<T> handler) where T : class => Runner.Subscribe(owner, handler);

    // Cached repositories stay visible (and keep their local paths) until the sync has completely finished.
    // Returns the number of repositories fetched.
    public static Task<int> Start(IGitHubService gitHub, IGitHubCacheService cache, string user, ILogger logger) =>
        Runner.Start("Finding repositories...", () => RunAsync(gitHub, cache, user, logger), logger);

    private static async Task<int> RunAsync(IGitHubService gitHub, IGitHubCacheService cache, string user, ILogger logger)
    {
        int fetched = 0;
        var started = DateTime.UtcNow;
        bool complete = await gitHub.StreamRepositoriesAsync(async batch =>
        {
            fetched += batch.Count;
            Runner.SetProgress($"Loading repositories: {fetched} found");

            await cache.SaveRepositoriesAsync(batch, user);
            Runner.Notify();
        });

        // Repositories that weren't seen again are gone or no longer match the filters, but only when every source was read
        if (complete)
        {
            await cache.RemoveRepositoriesNotFetchedSinceAsync(user, started);
        }
        else
        {
            logger.LogWarning("Some repositories couldn't be read, so cached repositories were not cleaned up");
        }

        return fetched;
    }
}
