using System;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

// The refresh item of the pages that load their data in the background. Refreshing keeps the cached items on screen and
// updates them as the new data arrives.
internal static class SyncRefresh
{
    public static string DescribeCache(DateTime? lastFetchTime, bool running, string progress, string fallback)
    {
        if (running)
        {
            return progress.Length > 0 ? progress : fallback;
        }

        return lastFetchTime.HasValue
            ? $"Last updated: {lastFetchTime.Value.ToLocalTime():HH:mm:ss} (from cache - click to refresh)"
            : "Never fetched (click to refresh)";
    }

    // What is shown in toasts, for example "pull requests". Start returns the number of items fetched.
    public static IListItem CreateItem(
        StableItemList list,
        string title,
        string subtitle,
        string what,
        Func<bool> isRunning,
        Func<Task<int>> start,
        ILogger logger) =>
        list.GetOrCreate(
            $"refresh|{subtitle}",
            () => new ListItem(CreateCommand(what, isRunning, start, logger))
            {
                Title = title,
                Subtitle = subtitle
            });

    private static AnonymousCommand CreateCommand(string what, Func<bool> isRunning, Func<Task<int>> start, ILogger logger) => new(() =>
    {
        logger.LogInformation("Refresh button clicked - refreshing {What}", what);

        if (isRunning())
        {
            new ToastStatusMessage($"The {what} are already loading").Show();
            return;
        }

        new ToastStatusMessage($"Refreshing {what}...").Show();
        _ = start().ContinueWith(task =>
        {
            string message = task.IsCompletedSuccessfully
                ? $"Refreshed {task.Result} {what}"
                : $"Refreshing {what} failed";
            new ToastStatusMessage(message).Show();
        }, TaskScheduler.Default);
    })
    {
        Name = "Refresh",
        Result = CommandResult.KeepOpen()
    };
}
