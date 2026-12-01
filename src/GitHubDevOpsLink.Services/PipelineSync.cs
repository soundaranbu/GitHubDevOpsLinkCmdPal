using GitHubDevOpsLink.Services.Models;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Fetches the pipelines one at a time and saves them in small batches, so pages can show them while the rest is still loading.
public static class PipelineSync
{
    private const int BatchSize = 5;
    private static readonly SyncRunner Runner = new();

    public static bool IsRunning => Runner.IsRunning;

    // For example "Loading pipelines: 12 of 80"; empty when nothing is running
    public static string Progress => Runner.Progress;

    public static bool HasCompleted => Runner.HasCompleted;

    public static void ResetCompleted() => Runner.ResetCompleted();

    // Makes subscribed pages rebuild, for example after the cache was cleared
    public static void Notify() => Runner.Notify();

    public static void Subscribe<T>(T owner, Action<T> handler) where T : class => Runner.Subscribe(owner, handler);

    // Cached pipelines stay visible until the sync has completely finished. Returns the number of pipelines fetched.
    public static Task<int> Start(IAzureDevOpsService azureDevOps, IAzureDevOpsCacheService cache, string organization, IReadOnlyCollection<string> projects, ILogger logger) =>
        Runner.Start("Finding pipelines...", () => RunAsync(azureDevOps, cache, organization, projects, logger), logger);

    private static async Task<int> RunAsync(IAzureDevOpsService azureDevOps, IAzureDevOpsCacheService cache, string organization, IReadOnlyCollection<string> projects, ILogger logger)
    {
        int fetched = 0;
        var pending = new List<PipelineViewModel>();
        var started = DateTime.UtcNow;

        async Task FlushAsync()
        {
            if (pending.Count == 0)
            {
                return;
            }

            await cache.SavePipelinesAsync(pending, organization);
            pending.Clear();
            Runner.Notify();
        }

        bool complete = await azureDevOps.StreamPipelineViewModelsAsync(async (pipeline, done, total) =>
        {
            fetched++;
            pending.Add(pipeline);
            Runner.SetProgress($"Loading pipelines: {done} of {total}");

            if (pending.Count >= BatchSize || done == total)
            {
                await FlushAsync();
            }
        });

        await FlushAsync();

        // An empty result can't be told apart from a failed request, so nothing is removed then
        if (complete && fetched > 0)
        {
            await cache.RemovePipelinesNotFetchedSinceAsync(organization, projects, started);
        }
        else
        {
            logger.LogWarning("Pipelines were not completely read, so cached pipelines were not cleaned up");
        }

        return fetched;
    }
}
