using System.Linq;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Dock;

// Counts mirror what the list pages show: they read the SQLite cache and only call the remote API when the cache is empty.
internal static class DockCountLoaders
{
    private const string NotAuthenticated = "Not authenticated";

    private static readonly object UserLock = new();
    private static readonly System.Threading.SemaphoreSlim PullRequestFetchLock = new(1, 1);
    private static string? _cachedUserToken;
    private static string? _cachedUser;

    public static async Task<int?> LoadGitHubRepositoriesAsync(bool allowRemoteFetch)
    {
        var gitHub = ServiceContainer.GetService<IGitHubService>();
        var cache = ServiceContainer.GetService<IGitHubCacheService>();

        string? user = await GetGitHubUserAsync(gitHub);
        if (user is null)
        {
            return null;
        }

        var cached = await cache.GetCachedRepositoriesAsync(user);
        if (cached.Count == 0 && allowRemoteFetch)
        {
            // Joins the sync of the repositories page when one is already running
            var logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger(nameof(DockCountLoaders));
            await RepositorySync.Start(gitHub, cache, user, logger);
            cached = await cache.GetCachedRepositoriesAsync(user);
        }

        return cached.Count;
    }

    public static Task<int?> LoadGitHubPullRequestsAsync(bool allowRemoteFetch) =>
        LoadGitHubPullRequestsAsync(allowRemoteFetch, PullRequestScope.All);

    public static async Task<int?> LoadGitHubPullRequestsAsync(bool allowRemoteFetch, PullRequestScope scope)
    {
        var gitHub = ServiceContainer.GetService<IGitHubService>();
        var cache = ServiceContainer.GetService<IGitHubCacheService>();

        string? user = await GetGitHubUserAsync(gitHub);
        if (user is null)
        {
            return null;
        }

        var cached = await cache.GetCachedPullRequestsAsync(user);
        if (cached.Count == 0 && allowRemoteFetch)
        {
            // Several PR bands refresh together; only the first one fetches and the rest reuse the saved cache
            await PullRequestFetchLock.WaitAsync();
            try
            {
                cached = await cache.GetCachedPullRequestsAsync(user);
                if (cached.Count == 0)
                {
                    var logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger(nameof(DockCountLoaders));
                    await PullRequestSync.Start(gitHub, cache, user, refresh: false, logger);
                    cached = await cache.GetCachedPullRequestsAsync(user);
                }
            }
            finally
            {
                PullRequestFetchLock.Release();
            }
        }

        return cached.Count(pr => scope.Matches(pr, user, gitHub.Configuration?.ReviewTopics));
    }

    public static async Task<int?> LoadAzureDevOpsPipelinesAsync(bool allowRemoteFetch)
    {
        var azureDevOps = ServiceContainer.GetService<IAzureDevOpsService>();
        var cache = ServiceContainer.GetService<IAzureDevOpsCacheService>();

        if (!azureDevOps.IsConfigured())
        {
            return null;
        }

        string organization = azureDevOps.Configuration?.Organization ?? string.Empty;
        string project = azureDevOps.Configuration?.Project ?? string.Empty;

        var cached = await cache.GetCachedPipelinesAsync(organization, project);
        if (cached.Count > 0)
        {
            return cached.Count;
        }

        if (!allowRemoteFetch)
        {
            return 0;
        }

        var logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger(nameof(DockCountLoaders));
        await PipelineSync.Start(azureDevOps, cache, organization, project, logger);
        return (await cache.GetCachedPipelinesAsync(organization, project)).Count;
    }

    // The user name only changes with the token, so avoid an API round trip on every refresh.
    private static async Task<string?> GetGitHubUserAsync(IGitHubService gitHub)
    {
        string? token = gitHub.Configuration?.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        lock (UserLock)
        {
            if (_cachedUser is not null && _cachedUserToken == token)
            {
                return _cachedUser;
            }
        }

        string user = await gitHub.GetCurrentUserAsync();
        if (user == NotAuthenticated)
        {
            return null;
        }

        lock (UserLock)
        {
            _cachedUserToken = token;
            _cachedUser = user;
        }

        return user;
    }
}
