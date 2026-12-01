using System;
using System.Collections.Generic;
using System.Linq;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class GitHubRepoPipelinesPage : ListPage
{
    private readonly IAzureDevOpsService _azureDevOpsService;
    private readonly IAzureDevOpsCacheService _azureDevOpsCacheService;
    private readonly ILogger<GitHubRepoPipelinesPage> _logger;
    private readonly GitHubRepositoryEntity _repository;
    private readonly StableItemList _itemList = new();

    public GitHubRepoPipelinesPage(GitHubRepositoryEntity repository)
    {
        _repository = repository;
        _azureDevOpsService = ServiceContainer.GetService<IAzureDevOpsService>();
        _azureDevOpsCacheService = ServiceContainer.GetService<IAzureDevOpsCacheService>();
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<GitHubRepoPipelinesPage>();

        Icon = PageIcons.Pipelines;
        Title = $"Pipelines for {repository.Name}";
        Name = "Repo Pipelines";
        
        // Pipelines are saved as they arrive, so the list is rebuilt after every batch
        PipelineSync.Subscribe(this, static page => page.RaiseItemsChanged());

        _logger.LogDebug("GitHubRepoPipelinesPage initialized for repository: {RepoName}", repository.Name);
    }

    private RefreshFeedback? _refresh;

    private RefreshFeedback Refresh => _refresh ??= new RefreshFeedback(this, "pipelines", () => RaiseItemsChanged());

    public override IListItem[] GetItems() => Refresh.Build(_itemList, BuildItems, () => PipelineSync.IsRunning);

    private IListItem[] BuildItems()
    {
        _logger.LogInformation("GitHubRepoPipelinesPage.GetItems() - Loading pipelines for repository: {RepoFullName}", _repository.FullName);
        
        try
        {
            // Check if Azure DevOps is configured
            _logger.LogDebug("Checking Azure DevOps configuration");
            bool isConfigured = _azureDevOpsService.IsConfigured();

            if (!isConfigured)
            {
                _logger.LogWarning("Azure DevOps is not configured");
                return
                [
                    new ListItem(new DevOpsConfigPage())
                    {
                        Title = "Configure Azure DevOps",
                        Subtitle = "Click here to set up your Azure DevOps organization and PAT"
                    },
                    new ListItem(new NoOpCommand())
                    {
                        Title = "Azure DevOps Configuration Required",
                        Subtitle = "Configure Azure DevOps to see pipelines for this repository"
                    }
                ];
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

            // The cache is shown right away. When nothing was ever fetched the pipelines load in the background.
            _logger.LogDebug("Attempting to retrieve cached pipelines for repository: {RepoUrl}", _repository.HtmlUrl);
            var cachedPipelines = _azureDevOpsCacheService
                                  .GetCachedPipelinesByRepositoryAsync(_repository.HtmlUrl)
                                  .GetAwaiter()
                                  .GetResult();

            _logger.LogInformation("Found {CachedPipelineCount} cached pipelines for repository", cachedPipelines.Count);

            if (cachedPipelines.Count == 0 && !lastFetchTime.HasValue && !PipelineSync.HasCompleted)
            {
                _logger.LogInformation("No cache found - loading pipelines from Azure DevOps API in the background");
                _ = PipelineSync.Start(_azureDevOpsService, _azureDevOpsCacheService, organization, project, _logger);
            }

            bool syncing = PipelineSync.IsRunning;
            var pipelines = cachedPipelines.Select(p => _azureDevOpsCacheService.ConvertToViewModel(p)).ToList();

            var items = new List<IListItem>();

            string cacheInfo = SyncRefresh.DescribeCache(lastFetchTime, syncing, PipelineSync.Progress, "Loading pipelines...");
            _logger.LogDebug("Cache info: {CacheInfo}", cacheInfo);

            items.Add(SyncRefresh.CreateItem(
                _itemList,
                "Refresh Pipelines",
                cacheInfo,
                "pipelines",
                () => PipelineSync.IsRunning,
                () => PipelineSync.Start(_azureDevOpsService, _azureDevOpsCacheService, organization, project, _logger),
                _logger));

            // Add repository info header
            string headerSubtitle = $"Found {pipelines.Count} associated pipeline(s) (stored in SQLite database)";
            items.Add(_itemList.GetOrCreate(
                $"header|{headerSubtitle}",
                () => new ListItem(new NoOpCommand())
                {
                    Title = $"Repository: {_repository.FullName}",
                    Subtitle = headerSubtitle
                }));

            if (pipelines.Count == 0)
            {
                if (syncing)
                {
                    return items.ToArray();
                }

                _logger.LogInformation("No pipelines found for repository: {RepoFullName}", _repository.FullName);
                items.Add(_itemList.GetOrCreate(
                    "empty",
                    () => new ListItem(new NoOpCommand())
                    {
                        Title = "No Pipelines Found",
                        Subtitle = "No Azure DevOps pipelines are associated with this repository"
                    }));
            }
            else
            {
                _logger.LogDebug("Building list items for {PipelineCount} pipelines", pipelines.Count);
                // Add each pipeline with navigation to PipelineActionsPage
                foreach (var pipeline in pipelines)
                {
                    string subtitle = pipeline.Subtitle;

                    if (!string.IsNullOrEmpty(pipeline.Path))
                    {
                        subtitle = $"{subtitle} | Path: {pipeline.Path}";
                    }

                    _logger.LogTrace("Adding pipeline: {PipelineName} (ID: {PipelineId})", pipeline.Name, pipeline.Id);

                    items.Add(_itemList.GetOrCreate(
                        $"pipeline|{pipeline.Id}|{pipeline.Name}|{subtitle}|{pipeline.RepositoryUrl}|{pipeline.LastBuildId}",
                        () => new ListItem(new DevOpsPipelineActionsPage(pipeline, organization, project))
                        {
                            Title = pipeline.Name,
                            Subtitle = subtitle
                        }));
                }
            }

            _logger.LogInformation("GitHubRepoPipelinesPage.GetItems() - Completed successfully with {ItemCount} items", items.Count);
            return items.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading pipelines for repository: {RepoFullName}", _repository.FullName);
            return
            [
                new ListItem(new NoOpCommand())
                {
                    Title = "Error Loading Pipelines",
                    Subtitle = ex.Message
                }
            ];
        }
    }
}