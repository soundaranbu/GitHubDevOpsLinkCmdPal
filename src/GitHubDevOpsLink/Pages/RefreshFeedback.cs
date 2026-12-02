using System;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

// Gives refresh actions visible feedback: a toast when they start and finish, and the page's loading bar while
// the work and the list rebuild run. The work runs in the background so the click returns immediately.
internal sealed class RefreshFeedback(ListPage page, string what, Action raiseItemsChanged)
{
    private readonly ILogger _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<RefreshFeedback>();
    private readonly object _buildGate = new();
    private volatile bool _announceWhenBuilt;

    // Clears the cache in the background; the list rebuild that follows fetches fresh data.
    public AnonymousCommand CreateRefreshCommand(Action clearCache) => new(() => Start($"Refreshing {what}...", clearCache, announceWhenBuilt: true))
    {
        Name = "Refresh",
        Result = CommandResult.KeepOpen()
    };

    public void Start(string startMessage, Action work, bool announceWhenBuilt)
    {
        new ToastStatusMessage(startMessage).Show();
        page.IsLoading = true;

        _ = Task.Run(() =>
        {
            try
            {
                work();
                _announceWhenBuilt = announceWhenBuilt;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Refreshing {What} failed", what);
                page.IsLoading = false;
                new ToastStatusMessage($"Refreshing {what} failed: {ex.Message}").Show();
                return;
            }

            raiseItemsChanged();
        });
    }

    // keepLoading keeps the loading bar on after the build while a background sync is still filling the list
    // The host asks for items again while a build is still running (every saved batch raises a change), so builds of one
    // page wait for each other; they share the page's item list.
    public IListItem[] Build(StableItemList list, Func<IListItem[]> build, Func<bool>? keepLoading = null)
    {
        lock (_buildGate)
        {
            page.IsLoading = true;
            try
            {
                return list.Commit(build());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Building the {What} list failed", what);
                throw;
            }
            finally
            {
                page.IsLoading = keepLoading?.Invoke() ?? false;
                if (_announceWhenBuilt)
                {
                    _announceWhenBuilt = false;
                    new ToastStatusMessage($"Refreshed {what}").Show();
                }
            }
        }
    }
}
