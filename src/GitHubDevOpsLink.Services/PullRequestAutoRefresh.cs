using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Starts a pull request sync whenever the configured interval has passed. The interval is read on every check so a
// change on the config page applies without a restart.
public sealed class PullRequestAutoRefresh(IGitHubService gitHub, IGitHubCacheService cache, ILogger<PullRequestAutoRefresh> logger) : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

    private readonly CancellationTokenSource _stop = new();
    private int _started;
    private DateTime _lastRunUtc = DateTime.UtcNow;

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _ = Task.Run(() => RunAsync(_stop.Token));
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(CheckEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await RefreshIfDueAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshIfDueAsync()
    {
        try
        {
            var config = gitHub.Configuration;
            if (string.IsNullOrEmpty(config?.Token) || config.GetRefreshInterval() is not { } interval)
            {
                return;
            }

            // Pages and dock bands that find an empty cache start their own sync; the timer only keeps a loaded cache fresh
            if (DateTime.UtcNow - _lastRunUtc < interval || PullRequestSync.IsRunning)
            {
                return;
            }

            _lastRunUtc = DateTime.UtcNow;

            string user = await gitHub.GetCurrentUserAsync();
            if (!await gitHub.IsAuthenticatedAsync())
            {
                logger.LogDebug("Skipping the periodic pull request refresh: not authenticated");
                return;
            }

            logger.LogInformation("Periodic pull request refresh for {User} (every {Interval})", user, interval);
            await PullRequestSync.Start(gitHub, cache, user, refresh: false, logger);
        }
        // Boundary of a background task: a failed refresh is logged and retried at the next interval
        catch (Exception ex)
        {
            logger.LogError(ex, "Periodic pull request refresh failed");
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
