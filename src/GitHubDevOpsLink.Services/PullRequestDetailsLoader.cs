using System.Collections.Concurrent;
using GitHubDevOpsLink.Services.Models;

namespace GitHubDevOpsLink.Services;

// Loads the expensive per-pull-request data (reviews, checks, mergeable state, review threads) only for the pull requests
// the user created, is assigned to or is asked to review, and only after the list itself is already shown.
public static class PullRequestDetailsLoader
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<long, DateTime> LastAttempts = new();
    private static readonly object Gate = new();
    private static Task<bool>? _inFlight;

    // A manual refresh should not wait for the retry delay
    public static void ResetAttempts() => LastAttempts.Clear();

    public static bool HasPending(IEnumerable<GitHubPullRequestEntity> pullRequests, string user, IReadOnlyCollection<string>? reviewTopics) =>
        GetPending(pullRequests, user, reviewTopics).Count > 0;

    // Returns true when details were stored. Callers that arrive while a load is running share it.
    public static Task<bool> LoadAsync(IGitHubService gitHub, IGitHubCacheService cache, string user)
    {
        lock (Gate)
        {
            return _inFlight ??= RunAsync(gitHub, cache, user);
        }
    }

    private static async Task<bool> RunAsync(IGitHubService gitHub, IGitHubCacheService cache, string user)
    {
        try
        {
            // Let the caller get the shared task before the first await can complete synchronously
            await Task.Yield();

            var cached = await cache.GetCachedPullRequestsAsync(user);
            var pending = GetPending(cached, user, gitHub.Configuration?.ReviewTopics);
            if (pending.Count == 0)
            {
                return false;
            }

            var now = DateTime.UtcNow;
            foreach (var pr in pending)
            {
                LastAttempts[pr.Id] = now;
            }

            var references = pending
                .Select(ToReference)
                .OfType<PullRequestReference>()
                .ToList();

            var details = await gitHub.GetPullRequestDetailsAsync(references);

            // An empty checks status means the pull request couldn't be read, so it stays pending for a later retry
            var loaded = details
                .Where(kv => kv.Value.ChecksStatus.Length > 0)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            if (loaded.Count == 0)
            {
                return false;
            }

            await cache.UpdatePullRequestDetailsAsync(loaded);
            return true;
        }
        finally
        {
            lock (Gate)
            {
                _inFlight = null;
            }
        }
    }

    private static List<GitHubPullRequestEntity> GetPending(IEnumerable<GitHubPullRequestEntity> pullRequests, string user, IReadOnlyCollection<string>? reviewTopics)
    {
        var now = DateTime.UtcNow;
        return pullRequests
            .Where(pr => pr.ChecksStatus.Length == 0 && pr.InvolvesUser(user, reviewTopics))
            .Where(pr => !LastAttempts.TryGetValue(pr.Id, out var last) || now - last >= RetryDelay)
            .ToList();
    }

    private static PullRequestReference? ToReference(GitHubPullRequestEntity pr)
    {
        int slash = pr.RepositoryFullName.IndexOf('/');
        if (slash <= 0 || slash == pr.RepositoryFullName.Length - 1)
        {
            return null;
        }

        return new PullRequestReference(pr.Id, pr.RepositoryFullName[..slash], pr.RepositoryFullName[(slash + 1)..], (int)pr.Number);
    }
}
