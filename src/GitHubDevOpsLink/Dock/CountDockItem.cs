using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Dock;

// A dock button that shows a count in its title and refreshes itself in the background.
internal sealed partial class CountDockItem : ListItem, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RemoteFetchBackoff = TimeSpan.FromMinutes(15);

    private readonly string _label;
    private readonly Func<bool, Task<int?>> _loadCount;
    private readonly ILogger _logger;
    private readonly System.Timers.Timer _timer;
    private int _refreshing;
    private DateTime _lastRemoteFetchAttempt = DateTime.MinValue;

    // loadCount receives whether it may call the remote API when its local cache is empty.
    public CountDockItem(ICommand command, string label, IconInfo icon, Func<bool, Task<int?>> loadCount)
        : base(command)
    {
        _label = label;
        _loadCount = loadCount;
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger($"{nameof(CountDockItem)}.{label}");

        Title = "…";
        Subtitle = label;
        Icon = icon;

        _timer = new System.Timers.Timer(RefreshInterval.TotalMilliseconds) { AutoReset = true };
        _timer.Elapsed += (_, _) => _ = RefreshAsync();
        _timer.Start();

        _ = Task.Run(RefreshAsync);
    }

    private async Task RefreshAsync()
    {
        // Skip a tick if the previous refresh is still running
        if (Interlocked.Exchange(ref _refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            bool allowRemoteFetch = DateTime.UtcNow - _lastRemoteFetchAttempt >= RemoteFetchBackoff;
            if (allowRemoteFetch)
            {
                _lastRemoteFetchAttempt = DateTime.UtcNow;
            }

            int? count = await _loadCount(allowRemoteFetch);

            Title = count?.ToString(CultureInfo.CurrentCulture) ?? "–";
            Subtitle = count.HasValue ? _label : $"{_label} (not configured)";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to refresh dock count for {Label}", _label);
            Title = "–";
            Subtitle = $"{_label} (error)";
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    public void Dispose() => _timer.Dispose();
}
