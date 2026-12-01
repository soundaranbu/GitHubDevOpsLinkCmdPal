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

internal sealed partial class GitHubPullRequestsPage : DynamicListPage
{
    private readonly IGitHubService _githubService;
    private readonly IGitHubCacheService _githubCacheService;
    private readonly ILogger<GitHubPullRequestsPage> _logger;
    private const string AllTopicsId = "all";

    private readonly StableItemList _itemList = new();
    private readonly PullRequestScope _scope;
    private string _topicsKey = string.Empty;

    public GitHubPullRequestsPage(PullRequestScope scope = PullRequestScope.All)
    {
        _scope = scope;
        _githubService = ServiceContainer.GetService<IGitHubService>();
        _githubCacheService = ServiceContainer.GetService<IGitHubCacheService>();
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<GitHubPullRequestsPage>();

        Icon = PageIcons.ForScope(_scope);
        Title = _scope == PullRequestScope.All ? "GitHub Pull Requests" : $"Pull Requests: {_scope.Describe()}";
        Name = Title;
        
        // Pull requests are saved as they arrive, so the list is rebuilt after every batch
        PullRequestSync.Subscribe(this, static page => page.RaiseItemsChanged());

        _logger.LogDebug("GitHubPullRequestsPage initialized");
    }

    private RefreshFeedback? _refresh;

    private RefreshFeedback Refresh => _refresh ??= new RefreshFeedback(this, "pull requests", () => RaiseItemsChanged());

    public override IListItem[] GetItems() => Refresh.Build(_itemList, BuildItems, () => PullRequestSync.IsRunning);

    // The host's own filter would reorder the items and split the repo groups, so the page filters itself.
    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    private IListItem[] BuildItems()
    {
        _logger.LogInformation("GitHubPullRequestsPage.GetItems() - Starting to load GitHub pull requests");

        // Initialize items list with Configure GitHub as default first item
        // The config page reads the saved settings when it is created, so a changed config file gets a new item
        // instead of changing the command of a shared one while other builds or the host use it
        var configureItem = _itemList.GetOrCreate($"configure|{System.IO.File.GetLastWriteTimeUtc(AppDataPathManager.GetGitHubConfigPath()).Ticks}", () => new ListItem(new GitHubTokenConfigPage())
        {
            Title = "Configure GitHub",
            Subtitle = "Update token, organization, teams, or topics"
        });

        var items = new List<IListItem> { configureItem, _itemList.GetOrCreate("clearcache", () => ClearCacheCommand.CreateItem(CacheKind.PullRequests)) };
        string search = SearchText?.Trim() ?? string.Empty;
        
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
                    Subtitle = "You need to configure a Personal Access Token to access pull requests"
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
            if (_scope != PullRequestScope.All)
                filters.Add(_scope.Describe());
            if (_scope == PullRequestScope.ReviewRequestedFromMe && _githubService.Configuration?.ReviewTopics is { Length: > 0 } reviewTopicNames)
                filters.Add($"Review topics: {string.Join(", ", reviewTopicNames)}");
            if (!string.IsNullOrEmpty(organization))
                filters.Add($"Org: {organization}");
            if (teamNames is { Length: > 0 })
                filters.Add($"Teams: {string.Join(", ", teamNames)}");
            if (topics is { Length: > 0 })
                filters.Add($"Topics: {string.Join(", ", topics)}");
            
            string filterInfo = filters.Count > 0 ? string.Join(" | ", filters) : "No filters applied";
            _logger.LogInformation("GitHub filters: {FilterInfo}", filterInfo);

            // Check database for cached data
            _logger.LogDebug("Checking database for cached pull requests for user: {UserName}", userName);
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
            _logger.LogDebug("Attempting to retrieve cached pull requests");
            var pullRequests = _githubCacheService.GetCachedPullRequestsAsync(userName)
                                                  .GetAwaiter()
                                                  .GetResult();

            _logger.LogInformation("Found {CachedCount} pull requests in cache", pullRequests.Count);

            if (pullRequests.Count == 0 && !PullRequestSync.HasCompleted)
            {
                _logger.LogInformation("No cache found - loading pull requests from GitHub API in the background");
                _ = PullRequestSync.Start(_githubService, _githubCacheService, userName, refresh: false, _logger);
            }

            bool syncing = PullRequestSync.IsRunning;

            string[]? reviewTopics = _githubService.Configuration?.ReviewTopics;
            LoadDetailsInBackground(pullRequests, userName);
            pullRequests = pullRequests.Where(pr => _scope.Matches(pr, userName, reviewTopics)).ToList();

            string cacheInfo = PullRequestRefresh.DescribeCache(lastFetchTime, syncing);
            _logger.LogDebug("Cache info: {CacheInfo}", cacheInfo);

            var refreshItem = PullRequestRefresh.CreateItem(_itemList, _githubService, _githubCacheService, userName, cacheInfo, _logger);

            if (pullRequests.Count == 0)
            {
                if (syncing)
                {
                    items.Add(refreshItem);
                    return items.ToArray();
                }

                _logger.LogWarning("No pull requests found for user: {UserName}", userName);
                items.Add(refreshItem);
                items.Add(new ListItem(new NoOpCommand())
                {
                    Title = $"No Open Pull Requests Found for {userName}",
                    Subtitle = $"No pull requests match your filters: {filterInfo}"
                });
                return items.ToArray();
            }

            items.Add(refreshItem);

            // Add header with user info and filters
            string headerSubtitle = $"Found {pullRequests.Count} open pull request(s) | {filterInfo}";
            items.Add(_itemList.GetOrCreate(
                $"header|{userName}|{headerSubtitle}",
                () => new ListItem(new NoOpCommand())
                {
                    Title = $"Logged in as: {userName}",
                    Subtitle = headerSubtitle
                }));

            UpdateTopicFilters(pullRequests);
            string topic = Filters is TopicFilters { CurrentFilterId: not AllTopicsId and { Length: > 0 } selected } ? selected : string.Empty;

            // Add pull requests
            if (search.Length > 0 || topic.Length > 0)
            {
                // While searching or filtering, only matching pull requests and their repo headers are shown
                items.Clear();
                pullRequests = pullRequests
                    .Where(pr => topic.Length == 0 || pr.TopicList.Contains(topic, StringComparer.OrdinalIgnoreCase))
                    .Where(pr => search.Length == 0 || ListSearch.Matches(search, pr.RepositoryFullName, pr.Title, pr.Author, $"#{pr.Number}", pr.Topics))
                    .ToList();

                if (pullRequests.Count == 0)
                {
                    string criteria = topic.Length > 0 ? $"topic '{topic}'" : string.Empty;
                    if (search.Length > 0)
                    {
                        criteria += (criteria.Length > 0 ? " and " : string.Empty) + $"'{search}'";
                    }

                    items.Add(_itemList.GetOrCreate(
                        $"nomatch|{topic}|{search}",
                        () => new ListItem(new NoOpCommand())
                        {
                            Title = "No matching pull requests",
                            Subtitle = $"Nothing matches {criteria}"
                        }));
                    return items.ToArray();
                }
            }

            _logger.LogDebug("Building list items for {PRCount} pull requests", pullRequests.Count);
            // GroupBy keeps the order of first appearance, so repos stay in the cache's order
            foreach (var repoGroup in pullRequests.GroupBy(pr => pr.RepositoryFullName))
            {
                string section = $"{repoGroup.Key} ({repoGroup.Count()})";

                // A section is a header item without a command; the host groups the items that follow it
                items.Add(_itemList.GetOrCreate($"section|{section}", () => new Separator(section)));
                foreach (var pr in repoGroup)
                {
                    string draftStatus = pr.IsDraft ? "[DRAFT] " : "";
                    string updatedAgo = GetTimeAgo(pr.UpdatedAt);
                    var display = PullRequestDisplay.Build(pr, updatedAgo);

                    _logger.LogTrace("Adding pull request: {PRTitle} ({RepoFullName}, Updated: {UpdatedAt})",
                        pr.Title, pr.RepositoryFullName, pr.UpdatedAt);

                    string title = $"{draftStatus}#{pr.Number} {pr.Title}";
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

            _logger.LogInformation("GitHubPullRequestsPage.GetItems() - Completed successfully with {ItemCount} items", items.Count);
            return items.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading GitHub pull requests");
            items.Add(new ListItem(new NoOpCommand())
            {
                Title = "Error Loading GitHub Pull Requests",
                Subtitle = ex.Message
            });
            return items.ToArray();
        }
    }

    // Reviews, checks and mergeable state need several API calls per pull request, so they are loaded after the list is shown
    // and only for the pull requests the user created, is assigned to or has to review.
    private void LoadDetailsInBackground(List<GitHubPullRequestEntity> pullRequests, string userName)
    {
        if (!PullRequestDetailsLoader.HasPending(pullRequests, userName, _githubService.Configuration?.ReviewTopics))
        {
            return;
        }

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

    // The dropdown only lists topics of cached pull requests, so it is replaced when the set of topics changes
    private void UpdateTopicFilters(List<GitHubPullRequestEntity> pullRequests)
    {
        var topicCounts = pullRequests
            .SelectMany(pr => pr.TopicList.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count());

        string key = string.Join('|', topicCounts.Select(kv => $"{kv.Key}:{kv.Value}"));
        if (key == _topicsKey)
        {
            return;
        }

        _topicsKey = key;
        string current = Filters?.CurrentFilterId ?? AllTopicsId;
        if (!topicCounts.ContainsKey(current))
        {
            current = AllTopicsId;
        }

        if (topicCounts.Count == 0)
        {
            Filters = null;
            return;
        }

        var filters = new TopicFilters(topicCounts) { CurrentFilterId = current };
        filters.PropChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Filters.CurrentFilterId))
            {
                RaiseItemsChanged();
            }
        };
        Filters = filters;
    }

    private sealed partial class TopicFilters(IReadOnlyDictionary<string, int> topics) : Filters
    {
        public override IFilterItem[] GetFilters()
        {
            var items = new List<IFilterItem>
            {
                new Filter { Id = AllTopicsId, Name = "All topics" },
                new Separator()
            };

            items.AddRange(topics.Select(kv => new Filter { Id = kv.Key, Name = $"{kv.Key} ({kv.Value})" }));
            return items.ToArray();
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
