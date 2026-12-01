using System;
using System.Collections.Generic;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class GitHubReposPage : ListPage
{
    private readonly IGitHubService _githubService;
    private readonly IGitHubCacheService _githubCacheService;
    private readonly ILocalRepositoryService _localRepositoryService;
    private readonly ILogger<GitHubReposPage> _logger;
    private readonly StableItemList _itemList = new();

    public GitHubReposPage()
    {
        _githubService = ServiceContainer.GetService<IGitHubService>();
        _githubCacheService = ServiceContainer.GetService<IGitHubCacheService>();
        _localRepositoryService = ServiceContainer.GetService<ILocalRepositoryService>();
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<GitHubReposPage>();

        Icon = PageIcons.Repositories;
        Title = "GitHub Repositories";
        Name = "GitHub Repos";
        
        // Repositories are saved as they arrive, so the list is rebuilt after every batch
        RepositorySync.Subscribe(this, static page => page.RaiseItemsChanged());

        _logger.LogDebug("GitHubReposPage initialized");
    }

    private RefreshFeedback? _refresh;

    private RefreshFeedback Refresh => _refresh ??= new RefreshFeedback(this, "repositories", () => RaiseItemsChanged());

    public override IListItem[] GetItems() => Refresh.Build(_itemList, BuildItems, () => RepositorySync.IsRunning);

    private IListItem[] BuildItems()
    {
        _logger.LogInformation("GitHubReposPage.GetItems() - Starting to load GitHub repositories");

        // Initialize items list with Configure GitHub as default first item
        // The config page reads the saved settings when it is created, so a changed config file gets a new item
        // instead of changing the command of a shared one while other builds or the host use it
        var configureItem = _itemList.GetOrCreate($"configure|{System.IO.File.GetLastWriteTimeUtc(AppDataPathManager.GetGitHubConfigPath()).Ticks}", () => new ListItem(new GitHubTokenConfigPage())
        {
            Title = "Configure GitHub",
            Subtitle = "Update token, organization, teams, or topics"
        });

        var items = new List<IListItem> { configureItem, _itemList.GetOrCreate("clearcache", () => ClearCacheCommand.CreateItem(CacheKind.Repositories)) };
        
        try
        {
            // Check if authenticated
            _logger.LogDebug("Checking GitHub authentication status");
            bool isAuthenticated = _githubService.IsAuthenticatedAsync()
                                                .GetAwaiter()
                                                .GetResult();

            if (!isAuthenticated)
            {
                _logger.LogWarning("User is not authenticated with GitHub");
                items.Add(new ListItem(new NoOpCommand())
                {
                    Title = "GitHub Authentication Required",
                    Subtitle = "You need to configure a Personal Access Token to access repositories"
                });
                return items.ToArray();
            }

            _logger.LogInformation("User is authenticated with GitHub");

            // Get current user
            _logger.LogDebug("Fetching current GitHub user");
            string userName = _githubService.GetCurrentUserAsync()
                                    .GetAwaiter()
                                    .GetResult();
            
            _logger.LogInformation("Current GitHub user: {UserName}", userName);

            // Get configuration
            string? organization = _githubService.Configuration?.Organization;
            string[]? teamNames = _githubService.Configuration?.TeamNames;
            string[]? topics = _githubService.Configuration?.Topics;

            // Build filter description
            var filters = new List<string>();
            if (!string.IsNullOrEmpty(organization))
                filters.Add($"Org: {organization}");
            if (teamNames != null && teamNames.Length > 0)
                filters.Add($"Teams: {string.Join(", ", teamNames)}");
            if (topics != null && topics.Length > 0)
                filters.Add($"Topics: {string.Join(", ", topics)}");
            
            string filterInfo = filters.Count > 0 ? string.Join(" | ", filters) : "No filters applied";
            _logger.LogInformation("GitHub filters: {FilterInfo}", filterInfo);

            // Check database for cached data
            _logger.LogDebug("Checking database for cached repositories for user: {UserName}", userName);
            var lastFetchTime = _githubCacheService.GetLastFetchTimeAsync(userName)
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

            // The cache is shown right away. When it is empty the repositories load in the background and appear as they arrive.
            _logger.LogDebug("Attempting to retrieve cached repositories");
            var repositories = _githubCacheService.GetCachedRepositoriesAsync(userName)
                                                  .GetAwaiter()
                                                  .GetResult();

            _logger.LogInformation("Found {CachedCount} repositories in cache", repositories.Count);

            if (repositories.Count == 0 && !RepositorySync.HasCompleted)
            {
                _logger.LogInformation("No cache found - loading repositories from GitHub API in the background");
                _ = RepositorySync.Start(_githubService, _githubCacheService, userName, _logger);
            }

            bool syncing = RepositorySync.IsRunning;
            string cacheInfo = SyncRefresh.DescribeCache(lastFetchTime, syncing, RepositorySync.Progress, "Loading repositories...");
            _logger.LogDebug("Cache info: {CacheInfo}", cacheInfo);

            var refreshItem = SyncRefresh.CreateItem(
                _itemList,
                "Refresh Remote Repositories",
                cacheInfo,
                "repositories",
                () => RepositorySync.IsRunning,
                () => RepositorySync.Start(_githubService, _githubCacheService, userName, _logger),
                _logger);

            if (repositories.Count == 0)
            {
                items.Add(refreshItem);

                if (!syncing)
                {
                    _logger.LogWarning("No repositories found for user: {UserName}", userName);
                    items.Add(new ListItem(new NoOpCommand())
                    {
                        Title = $"No Team Repositories Found for {userName}",
                        Subtitle = $"No repositories match your filters: {filterInfo}"
                    });
                }

                return items.ToArray();
            }

            items.Add(refreshItem);

            // Add scan local repositories option if work folder is configured
            string? workFolderPath = _githubService.Configuration?.WorkFolderPath;
            if (!string.IsNullOrWhiteSpace(workFolderPath))
            {
                items.Add(_itemList.GetOrCreate(
                    $"scan|{workFolderPath}",
                    () => new ListItem(
                        new AnonymousCommand(() =>
                        {
                            _logger.LogInformation("Scan Local Repositories clicked - scanning folder: {WorkFolderPath}", workFolderPath);

                            // Repositories carry their local path, so the list is rebuilt once the scan is done
                            Refresh.Start("Scanning local repositories. This may take a few seconds...", () =>
                            {
                                var localRepoService = ServiceContainer.GetService<ILocalRepositoryService>();
                                var githubService = ServiceContainer.GetService<IGitHubService>();
                                string user = githubService.GetCurrentUserAsync().GetAwaiter().GetResult();
                                localRepoService.ScanAndLinkRepositoriesAsync(workFolderPath, user).GetAwaiter().GetResult();
                                _logger.LogInformation("Local repositories scan and cleanup completed!");
                                new ToastStatusMessage("Local repositories scanned, linked, and invalid links cleaned up successfully!").Show();
                            }, announceWhenBuilt: false);
                        })
                        {
                            Name = "Refresh Local Repositories",
                            Result = CommandResult.KeepOpen()
                        })
                    {
                        Title = "Refresh Local Repositories",
                        Subtitle = $"Scan, link, and cleanup repos in: {workFolderPath}"
                    }));
            }

            // Add header with user info and filters
            string headerSubtitle = $"Found {repositories.Count} team repositories | {filterInfo}";
            items.Add(_itemList.GetOrCreate(
                $"header|{userName}|{headerSubtitle}",
                () => new ListItem(new NoOpCommand())
                {
                    Title = $"Logged in as: {userName}",
                    Subtitle = headerSubtitle
                }));

            // Add repositories
            _logger.LogDebug("Building list items for {RepositoryCount} repositories", repositories.Count);
            foreach (var repo in repositories)
            {
                string visibility = repo.Private ? "Private" : "Public";
                int stars = repo.StargazersCount;
                string language = repo.Language ?? "N/A";

                _logger.LogTrace("Adding repository: {RepoFullName} ({Visibility}, {Stars} stars, {Language})", 
                    repo.FullName, visibility, stars, language);

                string subtitle = $"{visibility} | ⭐ {stars} | Language: {language}";

                // LocalPath is part of the signature because the actions page is built from the repository
                items.Add(_itemList.GetOrCreate(
                    $"repo|{repo.FullName}|{subtitle}|{repo.LocalPath}",
                    () => new ListItem(new GitHubRepoActionsPage(repo))
                    {
                        Title = repo.FullName,
                        Subtitle = subtitle
                    }));
            }

            _logger.LogInformation("GitHubReposPage.GetItems() - Completed successfully with {ItemCount} items", items.Count);
            return items.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading GitHub repositories");
            items.Add(new ListItem(new NoOpCommand())
            {
                Title = "Error Loading GitHub Repositories",
                Subtitle = ex.Message
            });
            return items.ToArray();
        }
    }
}