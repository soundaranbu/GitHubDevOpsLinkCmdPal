using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class GitHubRepoPullRequestsPage : ListPage
{
    private readonly IGitHubService _githubService;
    private readonly IGitHubCacheService _githubCacheService;
    private readonly ILogger<GitHubRepoPullRequestsPage> _logger;
    private readonly GitHubRepositoryEntity _repository;
    private readonly StableItemList _itemList = new();

    public GitHubRepoPullRequestsPage(GitHubRepositoryEntity repository)
    {
        _repository = repository;
        _githubService = ServiceContainer.GetService<IGitHubService>();
        _githubCacheService = ServiceContainer.GetService<IGitHubCacheService>();
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<GitHubRepoPullRequestsPage>();

        Icon = PageIcons.PullRequests;
        Title = $"Pull Requests for {repository.Name}";
        Name = "Repo Pull Requests";

        // Pull requests are saved as they arrive, so the list is rebuilt after every batch
        PullRequestSync.Subscribe(this, static page => page.RaiseItemsChanged());
        _logger.LogDebug("GitHubRepoPullRequestsPage initialized for repository: {RepoName}", repository.Name);
    }

    private RefreshFeedback? _refresh;

    private RefreshFeedback Refresh => _refresh ??= new RefreshFeedback(this, "pull requests", () => RaiseItemsChanged());

    public override IListItem[] GetItems() => Refresh.Build(_itemList, BuildItems, () => PullRequestSync.IsRunning);

    private IListItem[] BuildItems()
    {
        _logger.LogInformation("GitHubRepoPullRequestsPage.GetItems() - Loading pull requests for repository: {RepoFullName}", _repository.FullName);
        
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
                return
                [
                    new ListItem(new GitHubTokenConfigPage())
                    {
                        Title = "⚙️ Configure GitHub",
                        Subtitle = "Click here to set up your GitHub configuration"
                    },
                    new ListItem(new NoOpCommand())
                    {
                        Title = "GitHub Authentication Required",
                        Subtitle = "Configure GitHub to see pull requests for this repository"
                    }
                ];
            }

            // Get current user
            string userName = _githubService.GetCurrentUserAsync()
                                            .GetAwaiter()
                                            .GetResult();
            
            _logger.LogInformation("Current GitHub user: {UserName}", userName);

            // Check database for cached pull requests
            _logger.LogDebug("Checking database for cached pull requests");
            var lastFetchTime = _githubCacheService.GetLastPullRequestFetchTimeAsync(userName)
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

            // The cache is shown right away. When it is empty the pull requests load in the background and appear as they arrive.
            _logger.LogDebug("Attempting to retrieve cached pull requests for user: {UserName}", userName);
            var allPullRequests = _githubCacheService.GetCachedPullRequestsAsync(userName)
                                                     .GetAwaiter()
                                                     .GetResult();

            _logger.LogInformation("Found {CachedCount} cached pull requests", allPullRequests.Count);

            if (allPullRequests.Count == 0 && !PullRequestSync.HasCompleted)
            {
                _logger.LogInformation("No cache found - loading pull requests from GitHub API in the background");
                _ = PullRequestSync.Start(_githubService, _githubCacheService, userName, refresh: false, _logger);
            }

            bool syncing = PullRequestSync.IsRunning;

            // Filter by repository
            if (PullRequestDetailsLoader.HasPending(allPullRequests, userName, _githubService.Configuration?.ReviewTopics))
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        if (await PullRequestDetailsLoader.LoadAsync(_githubService, _githubCacheService, userName))
                        {
                            RaiseItemsChanged();
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to load pull request details");
                    }
                });
            }
            var pullRequests = allPullRequests
                               .Where(pr => pr.RepositoryFullName.Equals(_repository.FullName, StringComparison.OrdinalIgnoreCase))
                               .ToList();

            _logger.LogInformation("Found {FilteredPRCount} pull requests for repository: {RepoFullName}", pullRequests.Count, _repository.FullName);

            var items = new List<IListItem>();

            string cacheInfo = PullRequestRefresh.DescribeCache(lastFetchTime, syncing);
            _logger.LogDebug("Cache info: {CacheInfo}", cacheInfo);

            items.Add(PullRequestRefresh.CreateItem(_itemList, _githubService, _githubCacheService, userName, cacheInfo, _logger));

            // Add repository info header
            string headerSubtitle = $"Found {pullRequests.Count} open pull request(s)";
            items.Add(_itemList.GetOrCreate(
                $"header|{headerSubtitle}",
                () => new ListItem(new NoOpCommand())
                {
                    Title = $"Repository: {_repository.FullName}",
                    Subtitle = headerSubtitle
                }));

            if (pullRequests.Count == 0 && syncing)
            {
                items.Add(_itemList.GetOrCreate(
                    "loading",
                    () => new ListItem(new NoOpCommand())
                    {
                        Title = "Loading pull requests...",
                        Subtitle = "They appear here as they are fetched"
                    }));
            }
            else if (pullRequests.Count == 0)
            {
                _logger.LogInformation("No pull requests found for repository: {RepoFullName}", _repository.FullName);
                items.Add(_itemList.GetOrCreate(
                    "empty",
                    () => new ListItem(new NoOpCommand())
                    {
                        Title = "No Open Pull Requests",
                        Subtitle = "No open pull requests found for this repository"
                    }));
            }
            else
            {
                _logger.LogDebug("Building list items for {PRCount} pull requests", pullRequests.Count);
                foreach (var pr in pullRequests)
                {
                    string draftStatus = pr.IsDraft ? "[DRAFT] " : "";
                    string updatedAgo = GetTimeAgo(pr.UpdatedAt);
                    var display = PullRequestDisplay.Build(pr, updatedAgo);

                    _logger.LogTrace("Adding pull request: {PRTitle} (#{PRNumber})", pr.Title, pr.Number);

                    string title = $"{draftStatus}#{pr.Number}: {pr.Title}";
                    string subtitle = display.Subtitle;

                    items.Add(_itemList.GetOrCreate(
                        $"pr|{pr.HtmlUrl}|{title}|{display.Key}",
                        () => new ListItem(new OpenUrlCommand(pr.HtmlUrl))
                        {
                            Title = title,
                            Subtitle = subtitle,
                            Tags = display.Tags
                        }));
                }
            }

            _logger.LogInformation("GitHubRepoPullRequestsPage.GetItems() - Completed successfully with {ItemCount} items", items.Count);
            return items.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading pull requests for repository: {RepoFullName}", _repository.FullName);
            return
            [
                new ListItem(new NoOpCommand())
                {
                    Title = "Error Loading Pull Requests",
                    Subtitle = ex.Message
                }
            ];
        }
    }

    private static string GetTimeAgo(DateTime dateTime)
    {
        var timeSpan = DateTime.UtcNow - dateTime;

        if (timeSpan.TotalMinutes < 1)
            return "just now";
        if (timeSpan.TotalMinutes < 60)
            return $"{(int)timeSpan.TotalMinutes}m ago";
        if (timeSpan.TotalHours < 24)
            return $"{(int)timeSpan.TotalHours}h ago";
        if (timeSpan.TotalDays < 7)
            return $"{(int)timeSpan.TotalDays}d ago";
        if (timeSpan.TotalDays < 30)
            return $"{(int)(timeSpan.TotalDays / 7)}w ago";
        if (timeSpan.TotalDays < 365)
            return $"{(int)(timeSpan.TotalDays / 30)}mo ago";
        
        return $"{(int)(timeSpan.TotalDays / 365)}y ago";
    }
}