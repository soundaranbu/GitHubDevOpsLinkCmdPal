using GitHubDevOpsLink.Services.Data;

namespace GitHubDevOpsLink.Services;

// Each method empties one kind of cached data and lets the pages load it again the next time they need it.
public static class CacheMaintenance
{
    public static async Task ClearRepositoriesAsync(IGitHubCacheService cache, string user)
    {
        await cache.ClearCacheAsync(user);
        RepositorySync.ResetCompleted();
        RepositorySync.Notify();
    }

    public static async Task ClearPullRequestsAsync(IGitHubCacheService cache, string user)
    {
        await cache.ClearPullRequestCacheAsync(user);
        PullRequestDetailsLoader.ResetAttempts();
        PullRequestSync.ResetCompleted();
        PullRequestSync.Notify();
    }

    public static async Task ClearPipelinesAsync(IAzureDevOpsCacheService cache, string organization, IReadOnlyCollection<string> projects)
    {
        await cache.ClearCacheAsync(organization, projects);
        PipelineSync.ResetCompleted();
        PipelineSync.Notify();
    }

    public static async Task ClearAllAsync(IDatabaseService database)
    {
        await database.ClearAllAsync();

        PullRequestDetailsLoader.ResetAttempts();
        PullRequestSync.ResetCompleted();
        RepositorySync.ResetCompleted();
        PipelineSync.ResetCompleted();

        PullRequestSync.Notify();
        RepositorySync.Notify();
        PipelineSync.Notify();
    }
}
