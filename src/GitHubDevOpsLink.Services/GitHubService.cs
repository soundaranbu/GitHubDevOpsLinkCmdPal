using System.Text.Json;
using GitHubDevOpsLink.Services.Models;
using Microsoft.Extensions.Logging;
using Octokit;
using GitHubJsonContext = GitHubDevOpsLink.Services.Models.GitHubJsonContext;

namespace GitHubDevOpsLink.Services;

public sealed class GitHubService : IGitHubService
{
    private readonly ILogger<GitHubService> _logger;
    private GitHubClient _client;
    private GitHubConfiguration? _config;
    private readonly ConfigFileStore<GitHubConfiguration> _configStore;
    private readonly GitHubPullRequestDetailsClient _detailsClient;

    public GitHubService(ILogger<GitHubService> logger)
    {
        _logger = logger;
        _configStore = new ConfigFileStore<GitHubConfiguration>(
            "GitHub",
            AppDataPathManager.GetGitHubConfigPath,
            GitHubJsonContext.Default.GitHubConfiguration,
            c => c.Token,
            (c, token) => new GitHubConfiguration
            {
                Token = token,
                Organization = c.Organization,
                TeamNames = c.TeamNames,
                Topics = c.Topics,
                ReviewTopics = c.ReviewTopics,
                WorkFolderPath = c.WorkFolderPath,
                RefreshIntervalMinutes = c.RefreshIntervalMinutes
            },
            logger);
        _config = LoadConfiguration();
        _client = GetClient();
        _detailsClient = new GitHubPullRequestDetailsClient(() => _client, () => _config?.Token, logger);
    }

    public GitHubConfiguration? Configuration => _config;

    private GitHubConfiguration? LoadConfiguration() => _configStore.Load();

    public void SaveConfig(string token, string? organization, string[]? teamNames, string[]? topics, string[]? reviewTopics, string? workFolderPath, int? refreshIntervalMinutes)
    {
        var config = new GitHubConfiguration
        {
            Token = token,
            Organization = organization,
            TeamNames = teamNames,
            Topics = topics,
            ReviewTopics = reviewTopics,
            WorkFolderPath = workFolderPath,
            RefreshIntervalMinutes = refreshIntervalMinutes
        };

        _configStore.Save(config);

        _config = LoadConfiguration();
        _client = GetClient();

        // An empty cache may be loaded again with the new settings
        PullRequestSync.ResetCompleted();
        RepositorySync.ResetCompleted();
    }

    private GitHubClient GetClient()
    {
        _client = new GitHubClient(new ProductHeaderValue(nameof(GitHubService)));

        if (!string.IsNullOrEmpty(_config?.Token))
        {
            _client.Credentials = new Credentials(_config?.Token);
        }

        return _client;
    }

    public async Task<bool> IsAuthenticatedAsync()
    {
        try
        {
            var user = await _client.User.Current();
            return user != null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GitHub authentication failed");
            return false;
        }
    }

    public async Task<GitHubConnectionResult> ValidateConnectionAsync(string token, string? organization)
    {
        var client = new GitHubClient(new ProductHeaderValue(nameof(GitHubService)))
        {
            Credentials = new Credentials(token)
        };
        client.SetRequestTimeout(TimeSpan.FromSeconds(15));

        string step = "authenticating with GitHub";

        try
        {
            var user = await client.User.Current();

            // Fine-grained tokens report no scopes, so only classic tokens can be checked
            var scopes = client.GetLastApiInfo()?.OauthScopes;
            if (scopes is { Count: > 0 })
            {
                var missing = new List<string>();
                if (!scopes.Contains("repo"))
                {
                    missing.Add("repo");
                }

                if (!scopes.Any(s => s is "read:org" or "write:org" or "admin:org"))
                {
                    missing.Add("read:org");
                }

                if (missing.Count > 0)
                {
                    return new GitHubConnectionResult(false,
                        $"Connected as '{user.Login}', but the token is missing required scopes: {string.Join(", ", missing)}.");
                }
            }

            if (!string.IsNullOrWhiteSpace(organization))
            {
                step = $"accessing organization '{organization}'";
                await client.Organization.Get(organization);
                return new GitHubConnectionResult(true, $"Connected as '{user.Login}'. Organization '{organization}' is accessible.");
            }

            return new GitHubConnectionResult(true, $"Connected as '{user.Login}'.");
        }
        catch (AuthorizationException)
        {
            return new GitHubConnectionResult(false, "GitHub rejected the token (401 Bad credentials). It may be invalid, expired or revoked.");
        }
        catch (RateLimitExceededException ex)
        {
            return new GitHubConnectionResult(false, $"GitHub API rate limit exceeded. Try again after {ex.Reset.LocalDateTime:t}.");
        }
        catch (ForbiddenException ex)
        {
            return new GitHubConnectionResult(false, $"Access was forbidden while {step} (403). {ex.Message}");
        }
        catch (NotFoundException)
        {
            return new GitHubConnectionResult(false, $"Not found while {step}. Check the organization name and that the token can access it (SSO-protected organizations need the token authorized).");
        }
        catch (ApiException ex)
        {
            return new GitHubConnectionResult(false, $"GitHub returned {(int)ex.StatusCode} while {step}: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            return new GitHubConnectionResult(false, $"Could not reach GitHub: {ex.Message}");
        }
        catch (TaskCanceledException)
        {
            return new GitHubConnectionResult(false, "The request to GitHub timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while validating GitHub connection");
            return new GitHubConnectionResult(false, $"Unexpected error while {step}: {ex.Message}");
        }
    }

    public async Task<List<Repository>> GetRepositoriesAsync()
    {
        var repositories = new List<Repository>();

        await StreamRepositoriesAsync(batch =>
        {
            repositories.AddRange(batch);
            return Task.CompletedTask;
        });

        return repositories.OrderBy(r => r.FullName).ToList();
    }

    public async Task<bool> StreamRepositoriesAsync(Func<IReadOnlyList<Repository>, Task> onBatch)
    {
        // The same repository might be in the organization and in several teams
        var seen = new HashSet<long>();

        async Task ReportAsync(IReadOnlyList<Repository> repositories)
        {
            var batch = repositories.Where(r => seen.Add(r.Id));

            if (_config?.Topics is { Length: > 0 })
            {
                batch = batch.Where(r => r.Topics != null && r.Topics.Any(t => _config.Topics.Contains(t, StringComparer.OrdinalIgnoreCase)));
            }

            var list = batch.ToList();
            if (list.Count > 0)
            {
                await onBatch(list);
            }
        }

        try
        {
            bool organizationsRead = await StreamOrganizationRepositoriesAsync(_config?.Organization, ReportAsync);
            bool teamsRead = await StreamConfiguredTeamRepositoriesAsync(ReportAsync);
            return organizationsRead && teamsRead;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve team repositories");
            return false;
        }
    }

    private async Task<bool> StreamConfiguredTeamRepositoriesAsync(Func<IReadOnlyList<Repository>, Task> onRepositories)
    {
        bool complete = true;

        try
        {
            var myTeams = await _client.Organization.Team.GetAllForCurrent();

            if (_config?.TeamNames is { Length: > 0 })
            {
                myTeams = myTeams.Where(t => _config.TeamNames.Contains(t.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            }

            foreach (var team in myTeams)
            {
                try
                {
                    var teamRepos = await _client.Organization.Team.GetAllRepositories(team.Id);
                    await onRepositories(teamRepos);
                }
                catch (Exception ex)
                {
                    complete = false;
                    _logger.LogError(ex, "Failed to retrieve repositories for team: {TeamName}", team.Name);
                }
            }
        }
        catch (Exception ex)
        {
            complete = false;
            _logger.LogError(ex, "Failed to retrieve team repositories");
        }

        return complete;
    }

    private async Task<bool> StreamOrganizationRepositoriesAsync(string? targetOrganization, Func<IReadOnlyList<Repository>, Task> onRepositories)
    {
        bool complete = true;
        int total = 0;

        var organizations = await _client.Organization.GetAllForCurrent();

        if (!string.IsNullOrEmpty(targetOrganization))
        {
            organizations = organizations.Where(o => o.Login.Equals(targetOrganization, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        foreach (var organization in organizations)
        {
            _logger.LogInformation("Retrieving repositories for organization: {Org}", organization.Login);

            try
            {
                // One page per request so each page can be reported while the next one is still being fetched
                var apiOptions = new ApiOptions
                {
                    PageSize = 100,
                    PageCount = 1,
                    StartPage = 1
                };

                IReadOnlyList<Repository> orgRepos;
                do
                {
                    orgRepos = await _client.Repository.GetAllForOrg(organization.Login, apiOptions);

                    _logger.LogInformation("Retrieved {Count} repositories for organization {Org} (Page {Page})", orgRepos.Count,  organization.Login, apiOptions.StartPage);

                    total += orgRepos.Count;
                    await onRepositories(orgRepos);
                    apiOptions.StartPage++;
                } while (orgRepos.Count == apiOptions.PageSize);
            }
            catch (Exception ex)
            {
                complete = false;
                _logger.LogError(ex, "Failed to retrieve repositories for organization {Org}", organization.Login);
            }
        }

        _logger.LogInformation("Total organization repositories retrieved: {TotalCount}", total);

        return complete;
    }

    public async Task<string> GetCurrentUserAsync()
    {
        try
        {
            var user = await _client.User.Current();
            return user.Login;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not determine the current GitHub user");
            return "Not authenticated";
        }
    }

    public async Task<List<PullRequest>> GetPullRequestsAsync()
    {
        var pullRequests = new List<PullRequest>();

        await StreamPullRequestsAsync(null, (batch, _, _) =>
        {
            pullRequests.AddRange(batch);
            return Task.CompletedTask;
        });

        return pullRequests.OrderByDescending(pr => pr.UpdatedAt).ToList();
    }

    public async Task<bool> StreamPullRequestsAsync(IReadOnlyList<(long Id, string FullName)>? repositories, Func<IReadOnlyList<PullRequest>, int, int, Task> onRepositoryFetched)
    {
        bool complete = true;

        try
        {
            repositories ??= (await GetRepositoriesAsync()).Select(r => (r.Id, r.FullName)).ToList();

            for (int i = 0; i < repositories.Count; i++)
            {
                var repo = repositories[i];
                IReadOnlyList<PullRequest> repoPullRequests = [];

                try
                {
                    var request = new PullRequestRequest
                    {
                        State = ItemStateFilter.Open
                    };

                    repoPullRequests = await _client.PullRequest.GetAllForRepository(repo.Id, request);
                }
                catch (Exception ex)
                {
                    complete = false;
                    _logger.LogError(ex, "Failed to retrieve pull requests for repository {Repo}", repo.FullName);
                }

                await onRepositoryFetched(repoPullRequests, i + 1, repositories.Count);
            }
        }
        catch (Exception ex)
        {
            complete = false;
            _logger.LogError(ex, "Failed to retrieve pull requests");
        }

        return complete;
    }

    public async Task<IReadOnlyList<PullRequestNotification>> GetPullRequestNotificationsAsync(DateTimeOffset since)
    {
        var notifications = await _client.Activity.Notifications.GetAllForCurrent(new NotificationsRequest { All = true, Since = since });

        var result = new List<PullRequestNotification>();
        foreach (var notification in notifications)
        {
            // The subject URL ends with the pull request number, for example .../repos/owner/repo/pulls/123
            if (notification.Subject.Type == "PullRequest"
                && int.TryParse(notification.Subject.Url?.Split('/')[^1], out int number)
                && DateTimeOffset.TryParse(notification.UpdatedAt, System.Globalization.CultureInfo.InvariantCulture, out var updatedAt))
            {
                result.Add(new PullRequestNotification(notification.Repository.Owner.Login, notification.Repository.Name, number, updatedAt));
            }
        }

        return result;
    }

    public Task<PullRequest> GetPullRequestAsync(string owner, string repository, int number) =>
        _client.PullRequest.Get(owner, repository, number);

    public Task<Dictionary<long, PullRequestDetails>> GetPullRequestDetailsAsync(IEnumerable<PullRequestReference> pullRequests) =>
        _detailsClient.GetPullRequestDetailsAsync(pullRequests);
}
