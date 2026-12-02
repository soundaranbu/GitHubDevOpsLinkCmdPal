using GitHubDevOpsLink.Services.Models;
using Microsoft.Extensions.Logging;
using Octokit;

namespace GitHubDevOpsLink.Services;

// Polls the GitHub notification inbox and updates only the pull requests that changed, so the cache follows GitHub between
// the periodic full syncs. The inbox is only read: nothing is marked as read, so the user's notifications stay as they are.
// It shares the on/off switch of the periodic refresh (an interval of 0 turns both off).
public sealed class PullRequestNotificationWatcher(IGitHubService gitHub, IGitHubCacheService cache, ILogger<PullRequestNotificationWatcher> logger) : IDisposable
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(60);

    // Notifications stay in the inbox while they are unread, so every poll starts a little before the last one to not miss
    // a thread that changed during it
    private static readonly TimeSpan Overlap = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, DateTimeOffset> _handled = new(StringComparer.OrdinalIgnoreCase);
    private int _started;
    private DateTimeOffset _since = DateTimeOffset.UtcNow;
    private bool _warnedAboutAccess;

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _ = Task.Run(() => RunAsync(_stop.Token));
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(PollEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await PollAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PollAsync()
    {
        try
        {
            var config = gitHub.Configuration;
            if (string.IsNullOrEmpty(config?.Token) || config.GetRefreshInterval() is null)
            {
                return;
            }

            // A full sync is already rewriting the cache; nothing is lost because _since only moves after a completed poll
            if (PullRequestSync.IsRunning)
            {
                return;
            }

            var pollStarted = DateTimeOffset.UtcNow;
            var changed = (await gitHub.GetPullRequestNotificationsAsync(_since))
                .GroupBy(n => $"{n.RepositoryFullName}#{n.Number}", StringComparer.OrdinalIgnoreCase)
                .Select(g => (Key: g.Key, Latest: g.MaxBy(n => n.UpdatedAt)!))
                .Where(c => !_handled.TryGetValue(c.Key, out var handledAt) || handledAt < c.Latest.UpdatedAt)
                .ToList();

            if (changed.Count > 0 && await UpdateCacheAsync(changed))
            {
                PullRequestSync.Notify();
            }

            _since = pollStarted - Overlap;
            _warnedAboutAccess = false;
        }
        catch (Exception ex) when (ex is AuthorizationException or ForbiddenException)
        {
            // Fine-grained tokens, and classic tokens without the notifications or repo scope, can't read the inbox
            if (!_warnedAboutAccess)
            {
                _warnedAboutAccess = true;
                logger.LogWarning(ex, "The token can't read GitHub notifications, so pull requests are only refreshed periodically");
            }
        }
        // Boundary of a background task: a failed poll is logged and tried again on the next tick
        catch (Exception ex)
        {
            logger.LogError(ex, "Polling GitHub notifications failed");
        }
    }

    // Returns whether the cache changed
    private async Task<bool> UpdateCacheAsync(List<(string Key, PullRequestNotification Latest)> changed)
    {
        string user = await gitHub.GetCurrentUserAsync();

        // Only repositories the pages show are kept; the configured organization, teams and topics already decided that
        var repositories = (await cache.GetCachedRepositoriesAsync(user))
            .Select(r => r.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool updated = false;
        foreach (var (key, notification) in changed)
        {
            if (!repositories.Contains(notification.RepositoryFullName))
            {
                _handled[key] = notification.UpdatedAt;
                continue;
            }

            try
            {
                var pullRequest = await gitHub.GetPullRequestAsync(notification.Owner, notification.Repository, notification.Number);
                if (pullRequest.State == ItemState.Open)
                {
                    // Details are reset so the page loads the new review and check state
                    await cache.SavePullRequestsAsync([pullRequest], user, resetDetails: true);
                }
                else
                {
                    await cache.RemovePullRequestAsync(pullRequest.Id);
                }

                _handled[key] = notification.UpdatedAt;
                updated = true;
                logger.LogInformation("Updated {Key} from a GitHub notification", key);
            }
            catch (NotFoundException)
            {
                logger.LogDebug("{Key} is gone or not accessible, ignoring its notification", key);
                _handled[key] = notification.UpdatedAt;
            }
            catch (Exception ex) when (ex is ApiException or HttpRequestException)
            {
                // Not marked as handled, so it is tried again while its thread is still inside the poll window
                logger.LogWarning(ex, "Couldn't update {Key} from a GitHub notification", key);
            }
        }

        return updated;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
