using System;
using System.Collections.Generic;
using System.Linq;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class DevOpsPipelinesPage : DynamicListPage
{
    private readonly IAzureDevOpsService _azureDevOpsService;
    private readonly IAzureDevOpsCacheService _azureDevOpsCacheService;
    private readonly ILogger<DevOpsPipelinesPage> _logger;
    private readonly StableItemList _itemList = new();

    public DevOpsPipelinesPage()
    {
        _azureDevOpsService = ServiceContainer.GetService<IAzureDevOpsService>();
        _azureDevOpsCacheService = ServiceContainer.GetService<IAzureDevOpsCacheService>();
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<DevOpsPipelinesPage>();

        Icon = PageIcons.Pipelines;
        Title = "Azure DevOps Pipelines";
        Name = "DevOps Pipelines";
        
        // Pipelines are saved as they arrive, so the list is rebuilt after every batch
        PipelineSync.Subscribe(this, static page => page.RaiseItemsChanged());

        _logger.LogDebug("DevOpsPipelinesPage initialized");
    }

    private RefreshFeedback? _refresh;

    private RefreshFeedback Refresh => _refresh ??= new RefreshFeedback(this, "pipelines", () => RaiseItemsChanged());

    public override IListItem[] GetItems() => Refresh.Build(_itemList, BuildItems, () => PipelineSync.IsRunning);

    // The host's own filter would reorder the items and split the repo groups, so the page filters itself.
    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    private IListItem[] BuildItems()
    {
        _logger.LogInformation("DevOpsPipelinesPage.GetItems() - Starting to load Azure DevOps pipelines");

        // Initialize items list with Configure Azure DevOps as default first item
        // The config page reads the saved settings when it is created, so a changed config file gets a new item
        // instead of changing the command of a shared one while other builds or the host use it
        var configureItem = _itemList.GetOrCreate($"configure|{System.IO.File.GetLastWriteTimeUtc(AppDataPathManager.GetAzureDevOpsConfigPath()).Ticks}", () => new ListItem(new DevOpsConfigPage())
        {
            Title = "Configure Azure DevOps",
            Subtitle = "Update organization, project, or PAT"
        });

        var items = new List<IListItem> { configureItem, _itemList.GetOrCreate("clearcache", () => ClearCacheCommand.CreateItem(CacheKind.Pipelines)) };
        string search = SearchText?.Trim() ?? string.Empty;
        
        try
        {
            // Check if configured
            _logger.LogDebug("Checking Azure DevOps configuration");
            bool isConfigured = _azureDevOpsService.IsConfigured();

            if (!isConfigured)
            {
                _logger.LogWarning("Azure DevOps is not configured");
                items.Add(new ListItem(new NoOpCommand())
                {
                    Title = "Azure DevOps Configuration Required",
                    Subtitle = "You need to configure your organization, project, and PAT to access pipelines"
                });
                return items.ToArray();
            }

            // Get organization and project from configuration
            var config = _azureDevOpsService.Configuration;
            string organization = config?.Organization ?? string.Empty;
            string project = config?.Project ?? string.Empty;
            
            _logger.LogInformation("Azure DevOps configured - Organization: {Organization}, Project: {Project}", organization, project);

            // Check database for cached pipelines
            _logger.LogDebug("Checking database for cached pipelines");
            var lastFetchTime = _azureDevOpsCacheService.GetLastFetchTimeAsync(organization, project)
                                                      .GetAwaiter()
                                                      .GetResult();

            if (lastFetchTime.HasValue)
            {
                _logger.LogDebug("Last fetch time from cache: {LastFetchTime}", lastFetchTime.Value);
            }
            else
            {
                _logger.LogDebug("No previous fetch time found in cache");
            }

            // The cache is shown right away. When it is empty the pipelines load in the background and appear as they arrive.
            _logger.LogDebug("Attempting to retrieve cached pipelines");
            var cachedPipelines = _azureDevOpsCacheService.GetCachedPipelinesAsync(organization, project)
                                                         .GetAwaiter()
                                                         .GetResult();

            _logger.LogInformation("Found {CachedPipelineCount} pipelines in cache", cachedPipelines.Count);

            if (cachedPipelines.Count == 0 && !PipelineSync.HasCompleted)
            {
                _logger.LogInformation("No cache found - loading pipelines from Azure DevOps API in the background");
                _ = PipelineSync.Start(_azureDevOpsService, _azureDevOpsCacheService, organization, project, _logger);
            }

            bool syncing = PipelineSync.IsRunning;
            var pipelineViewModels = cachedPipelines.Select(p => _azureDevOpsCacheService.ConvertToViewModel(p)).ToList();

            string cacheInfo = SyncRefresh.DescribeCache(lastFetchTime, syncing, PipelineSync.Progress, "Loading pipelines...");
            _logger.LogDebug("Cache info: {CacheInfo}", cacheInfo);

            var refreshItem = SyncRefresh.CreateItem(
                _itemList,
                "Refresh Pipelines",
                cacheInfo,
                "pipelines",
                () => PipelineSync.IsRunning,
                () => PipelineSync.Start(_azureDevOpsService, _azureDevOpsCacheService, organization, project, _logger),
                _logger);

            if (pipelineViewModels.Count == 0)
            {
                items.Add(refreshItem);

                if (!syncing)
                {
                    _logger.LogWarning("No pipelines found for organization: {Organization}, project: {Project}", organization, project);
                    items.Add(new ListItem(new NoOpCommand())
                    {
                        Title = $"No Pipelines Found in {organization}/{project}",
                        Subtitle = "No build pipelines found in the configured project"
                    });
                }

                return items.ToArray();
            }

            items.Add(refreshItem);

            // Add header with organization/project info
            string headerSubtitle = $"Found {pipelineViewModels.Count} pipeline(s) (stored in SQLite database)";
            items.Add(_itemList.GetOrCreate(
                $"header|{organization}|{project}|{headerSubtitle}",
                () => new ListItem(new NoOpCommand())
                {
                    Title = $"Organization: {organization} | Project: {project}",
                    Subtitle = headerSubtitle
                }));

            // Add pipelines from view models
            if (search.Length > 0)
            {
                // While searching, only matching pipelines and their repo headers are shown
                items.Clear();
                pipelineViewModels = pipelineViewModels
                    .Where(p => ListSearch.Matches(search, p.Name, GetRepositoryName(p.RepositoryUrl), p.RepositoryUrl, p.Path))
                    .ToList();

                if (pipelineViewModels.Count == 0)
                {
                    items.Add(_itemList.GetOrCreate(
                        $"nomatch|{search}",
                        () => new ListItem(new NoOpCommand())
                        {
                            Title = "No matching pipelines",
                            Subtitle = $"Nothing matches '{search}' by repository, pipeline name or path"
                        }));
                    return items.ToArray();
                }
            }

            _logger.LogDebug("Building list items for {PipelineCount} pipelines", pipelineViewModels.Count);
            // Repos alphabetically, with pipelines that have no repository last
            var groups = pipelineViewModels
                .GroupBy(p => GetRepositoryName(p.RepositoryUrl))
                .OrderBy(g => g.Key is null ? 1 : 0)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var repoGroup in groups)
            {
                string section = $"{repoGroup.Key ?? "No repository"} ({repoGroup.Count()})";

                // A section is a header item without a command; the host groups the items that follow it
                items.Add(_itemList.GetOrCreate($"section|{section}", () => new Separator(section)));
                foreach (var pipelineViewModel in repoGroup)
                {
                    // The repository is shown by the section header, so only the path is added
                    string subtitle = pipelineViewModel.Subtitle;

                    if (!string.IsNullOrEmpty(pipelineViewModel.Path))
                    {
                        subtitle = $"{subtitle} | Path: {pipelineViewModel.Path}";
                    }

                    _logger.LogTrace("Adding pipeline: {PipelineName} (ID: {PipelineId}, Path: {Path})",
                        pipelineViewModel.Name, pipelineViewModel.Id, pipelineViewModel.Path ?? "N/A");

                    items.Add(_itemList.GetOrCreate(
                        $"pipeline|{pipelineViewModel.Id}|{organization}|{project}|{pipelineViewModel.Name}|{subtitle}|{pipelineViewModel.RepositoryUrl}|{pipelineViewModel.LastBuildId}",
                        () => new ListItem(new DevOpsPipelineActionsPage(pipelineViewModel, organization, project))
                        {
                            Title = pipelineViewModel.Name,
                            Subtitle = subtitle
                        }));
                }
            }

            _logger.LogInformation("DevOpsPipelinesPage.GetItems() - Completed successfully with {ItemCount} items", items.Count);
            return items.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading Azure DevOps pipelines");
            items.Add(new ListItem(new NoOpCommand())
            {
                Title = "Error Loading Pipelines",
                Subtitle = ex.Message
            });
            return items.ToArray();
        }
    }

    // GitHub URLs become "owner/repo"; other URLs (e.g. Azure Repos) use their last path segment
    private static string? GetRepositoryName(string? repositoryUrl)
    {
        if (string.IsNullOrWhiteSpace(repositoryUrl))
        {
            return null;
        }

        if (!Uri.TryCreate(repositoryUrl, UriKind.Absolute, out var uri))
        {
            return repositoryUrl;
        }

        var segments = uri.AbsolutePath
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString)
            .ToArray();

        if (segments.Length == 0)
        {
            return repositoryUrl;
        }

        string name = segments[^1];
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) && segments.Length >= 2
            ? $"{segments[^2]}/{name}"
            : name;
    }
}