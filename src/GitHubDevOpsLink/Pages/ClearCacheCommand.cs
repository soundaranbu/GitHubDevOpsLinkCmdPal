using System;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Data;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink.Pages;

internal enum CacheKind
{
    All,
    Repositories,
    PullRequests,
    Pipelines
}

// Empties the cached data of one page (or of everything). It is loaded again the next time a page needs it.
internal sealed partial class ClearCacheCommand : InvokableCommand
{
    private readonly CacheKind _kind;

    public ClearCacheCommand(CacheKind kind)
    {
        _kind = kind;
        Name = Title(kind);
        Icon = new IconInfo("\uE74D");
    }

    public static string Title(CacheKind kind) => kind switch
    {
        CacheKind.Repositories => "Clear Repositories Cache",
        CacheKind.PullRequests => "Clear Pull Requests Cache",
        CacheKind.Pipelines => "Clear Pipelines Cache",
        _ => "Clear Cache"
    };

    public static string Subtitle(CacheKind kind) => kind switch
    {
        CacheKind.Repositories => "Remove the cached repositories (local repository links are removed too)",
        CacheKind.PullRequests => "Remove the cached pull requests and their details",
        CacheKind.Pipelines => "Remove the cached pipelines",
        _ => "Remove cached repositories, pull requests and pipelines (local repository links are removed too)"
    };

    private static string What(CacheKind kind) => kind switch
    {
        CacheKind.Repositories => "repositories",
        CacheKind.PullRequests => "pull requests",
        CacheKind.Pipelines => "pipelines",
        _ => "all"
    };

    public static ListItem CreateItem(CacheKind kind) => new(new ClearCacheCommand(kind))
    {
        Title = Title(kind),
        Subtitle = Subtitle(kind)
    };

    public override ICommandResult Invoke()
    {
        // A running sync would save its data again right after the cache was cleared
        if (IsSyncRunning())
        {
            new ToastStatusMessage($"The {What(_kind)} are still loading. Try again when that has finished.").Show();
            return CommandResult.KeepOpen();
        }

        _ = ClearAsync();
        return CommandResult.KeepOpen();
    }

    private bool IsSyncRunning() => _kind switch
    {
        CacheKind.Repositories => RepositorySync.IsRunning,
        CacheKind.PullRequests => PullRequestSync.IsRunning,
        CacheKind.Pipelines => PipelineSync.IsRunning,
        _ => RepositorySync.IsRunning || PullRequestSync.IsRunning || PipelineSync.IsRunning
    };

    private async Task ClearAsync()
    {
        string what = _kind == CacheKind.All ? "cache" : $"{What(_kind)} cache";

        try
        {
            new ToastStatusMessage($"Clearing the {what}...").Show();
            await ClearCoreAsync();
            new ToastStatusMessage($"The {what} was cleared").Show();
        }
        catch (Exception ex)
        {
            new ToastStatusMessage($"Clearing the {what} failed: {ex.Message}").Show();
        }
    }

    private async Task ClearCoreAsync()
    {
        switch (_kind)
        {
            case CacheKind.Repositories:
            case CacheKind.PullRequests:
            {
                var gitHub = ServiceContainer.GetService<IGitHubService>();
                var cache = ServiceContainer.GetService<IGitHubCacheService>();
                string user = await gitHub.GetCurrentUserAsync();

                if (_kind == CacheKind.Repositories)
                {
                    await CacheMaintenance.ClearRepositoriesAsync(cache, user);
                }
                else
                {
                    await CacheMaintenance.ClearPullRequestsAsync(cache, user);
                }

                break;
            }

            case CacheKind.Pipelines:
            {
                var config = ServiceContainer.GetService<IAzureDevOpsService>().Configuration;
                await CacheMaintenance.ClearPipelinesAsync(
                    ServiceContainer.GetService<IAzureDevOpsCacheService>(),
                    config?.Organization ?? string.Empty,
                    config?.Project ?? string.Empty);
                break;
            }

            default:
                await CacheMaintenance.ClearAllAsync(ServiceContainer.GetService<IDatabaseService>());
                break;
        }
    }
}
