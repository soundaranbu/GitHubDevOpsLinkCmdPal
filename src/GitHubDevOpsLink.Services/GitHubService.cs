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

    public GitHubService(ILogger<GitHubService> logger)
    {
        _logger = logger;
        _config = LoadConfiguration();
        _client = GetClient();
    }

    public GitHubConfiguration? Configuration => _config;

    private GitHubConfiguration? LoadConfiguration()
    {
        try
        {
            string configPath = AppDataPathManager.GetGitHubConfigPath();
            _logger.LogInformation("Loading GitHub configuration from: {ConfigPath}", configPath);

            if (File.Exists(configPath))
            {
                string jsonString = File.ReadAllText(configPath);
                var config = JsonSerializer.Deserialize(jsonString, GitHubJsonContext.Default.GitHubConfiguration);
                if (config != null)
                {
                    // A token saved before encryption was added is encrypted in the file now
                    bool migrate = !string.IsNullOrEmpty(config.Token) && !TokenProtector.IsProtected(config.Token);
                    config.Token = TokenProtector.Unprotect(config.Token);
                    if (migrate)
                    {
                        WriteConfigFile(config);
                    }
                    else if (config.Token == null)
                    {
                        _logger.LogWarning("The stored GitHub token could not be decrypted; enter it again in the GitHub configuration");
                    }
                }

                return config;
            }

            _logger.LogWarning("GitHub configuration file not found at: {ConfigPath}", configPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load GitHub configuration");
        }

        return null;
    }

    public void SaveConfig(string token, string? organization, string[]? teamNames, string[]? topics, string[]? reviewTopics, string? workFolderPath)
    {
        var config = new GitHubConfiguration
        {
            Token = token,
            Organization = organization,
            TeamNames = teamNames,
            Topics = topics,
            ReviewTopics = reviewTopics,
            WorkFolderPath = workFolderPath
        };

        WriteConfigFile(config);

        _config = LoadConfiguration();
        _client = GetClient();

        // An empty cache may be loaded again with the new settings
        PullRequestSync.ResetCompleted();
        RepositorySync.ResetCompleted();
    }

    // The token is encrypted in the file; the configuration object itself keeps it readable
    private static void WriteConfigFile(GitHubConfiguration config)
    {
        var stored = new GitHubConfiguration
        {
            Token = TokenProtector.Protect(config.Token),
            Organization = config.Organization,
            TeamNames = config.TeamNames,
            Topics = config.Topics,
            ReviewTopics = config.ReviewTopics,
            WorkFolderPath = config.WorkFolderPath
        };

        string jsonString = JsonSerializer.Serialize(stored, GitHubJsonContext.Default.GitHubConfiguration);
        File.WriteAllText(AppDataPathManager.GetGitHubConfigPath(), jsonString);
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

        // Order by full name
        return repositories.OrderBy(r => r.FullName).ToList();
    }

    public async Task<bool> StreamRepositoriesAsync(Func<IReadOnlyList<Repository>, Task> onBatch)
    {
        // The same repository might be in the organization and in several teams
        var seen = new HashSet<long>();

        async Task ReportAsync(IReadOnlyList<Repository> repositories)
        {
            var batch = repositories.Where(r => seen.Add(r.Id));

            // Filter by topics if specified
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
            // Get all teams for the current user
            var myTeams = await _client.Organization.Team.GetAllForCurrent();

            // Filter by team names if specified
            if (_config?.TeamNames is { Length: > 0 })
            {
                myTeams = myTeams.Where(t => _config.TeamNames.Contains(t.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            }

            foreach (var team in myTeams)
            {
                try
                {
                    // Get team repositories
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

        // Order by updated date (most recent first)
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
                    // Get open pull requests for each repository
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

    public async Task<Dictionary<long, PullRequestDetails>> GetPullRequestDetailsAsync(IEnumerable<PullRequestReference> pullRequests)
    {
        var details = new Dictionary<long, PullRequestDetails>();

        // Each pull request needs several calls, so keep the number in flight small to stay clear of the secondary rate limit
        using var gate = new SemaphoreSlim(4);
        var tasks = pullRequests.Select(async pr =>
        {
            await gate.WaitAsync();
            try
            {
                var result = await GetPullRequestDetailsAsync(pr);
                lock (details)
                {
                    details[pr.Id] = result;
                }
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);
        return details;
    }

    private async Task<PullRequestDetails> GetPullRequestDetailsAsync(PullRequestReference pr)
    {
        var reviewsTask = GetReviewersAsync(pr.Owner, pr.Repository, pr.Number);
        var threadsTask = GetUnresolvedThreadsAsync(pr.Owner, pr.Repository, pr.Number);

        // The head commit is needed for the checks, so the single pull request is fetched first
        var (sha, mergeableState) = await GetPullRequestHeadAsync(pr.Owner, pr.Repository, pr.Number);
        var (checksStatus, checksSummary) = sha.Length > 0
            ? await GetChecksAsync(pr.Owner, pr.Repository, sha)
            : (string.Empty, string.Empty);

        var (approvers, changesRequestedBy) = await reviewsTask;
        return new PullRequestDetails(approvers, changesRequestedBy, checksStatus, checksSummary, mergeableState, await threadsTask);
    }

    private static readonly HttpClient HttpApiClient = new() { Timeout = TimeSpan.FromSeconds(30) };

    // The calls Octokit can't make go through one client; every request gets the same authentication and headers
    private static HttpRequestMessage CreateApiRequest(HttpMethod method, string url, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.UserAgent.ParseAdd("GitHubDevOpsLink");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        return request;
    }

    // Whether a review thread is resolved is only exposed by the GraphQL API, not by REST
    private async Task<int?> GetUnresolvedThreadsAsync(string owner, string repository, int number)
    {
        string? token = _config?.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            const string query = "query($owner:String!,$name:String!,$number:Int!){repository(owner:$owner,name:$name){pullRequest(number:$number){reviewThreads(first:100){nodes{isResolved}}}}}";
            string body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["query"] = query,
                ["variables"] = new Dictionary<string, object> { ["owner"] = owner, ["name"] = repository, ["number"] = number }
            });

            using var request = CreateApiRequest(HttpMethod.Post, "https://api.github.com/graphql", token);
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

            using var response = await HttpApiClient.SendAsync(request);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (!document.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("repository", out var repo)
                || repo.ValueKind != JsonValueKind.Object)
            {
                _logger.LogWarning("GraphQL returned no review threads for pull request {Number} in {Owner}/{Repo}", number, owner, repository);
                return null;
            }

            var nodes = repo.GetProperty("pullRequest").GetProperty("reviewThreads").GetProperty("nodes");
            int unresolved = 0;
            foreach (var node in nodes.EnumerateArray())
            {
                if (!node.GetProperty("isResolved").GetBoolean())
                {
                    unresolved++;
                }
            }

            return unresolved;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to retrieve review threads for pull request {Number} in {Owner}/{Repo}", number, owner, repository);
            return null;
        }
    }

    private async Task<(List<string> Approvers, List<string> ChangesRequestedBy)> GetReviewersAsync(string owner, string repository, int number)
    {
        try
        {
            var reviews = await _client.PullRequest.Review.GetAll(owner, repository, number);

            // Only each reviewer's latest approval or change request counts; plain comments don't change it
            var latest = reviews
                .Where(r => r.User != null)
                .Where(r => r.State.Value is PullRequestReviewState.Approved or PullRequestReviewState.ChangesRequested or PullRequestReviewState.Dismissed)
                .GroupBy(r => r.User.Login, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(r => r.Id).Last())
                .ToList();

            return (
                latest.Where(r => r.State.Value == PullRequestReviewState.Approved).Select(r => r.User.Login).OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList(),
                latest.Where(r => r.State.Value == PullRequestReviewState.ChangesRequested).Select(r => r.User.Login).OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to retrieve reviews for pull request {Number} in {Owner}/{Repo}", number, owner, repository);
            return ([], []);
        }
    }

    // Octokit's check run models throw on values it doesn't know (for example an 'enterprise' app owner), so the response is read as plain JSON
    private async IAsyncEnumerable<(string Status, string? Conclusion)> GetCheckRunsAsync(string owner, string repository, string sha)
    {
        string? token = _config?.Token;
        const int pageSize = 100;

        for (int page = 1; page <= 10; page++)
        {
            using var request = CreateApiRequest(
                HttpMethod.Get,
                $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/commits/{Uri.EscapeDataString(sha)}/check-runs?per_page={pageSize}&page={page}",
                token);

            using var response = await HttpApiClient.SendAsync(request);
            response.EnsureSuccessStatusCode();

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var runs = document.RootElement.GetProperty("check_runs");
            int count = 0;
            foreach (var run in runs.EnumerateArray())
            {
                count++;
                string status = run.GetProperty("status").GetString() ?? string.Empty;
                string? conclusion = run.TryGetProperty("conclusion", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                yield return (status, conclusion);
            }

            if (count < pageSize)
            {
                yield break;
            }
        }
    }

    private async Task<(string Status, string Summary)> GetChecksAsync(string owner, string repository, string sha)
    {
        int total = 0;
        int passed = 0;
        bool failed = false;
        bool pending = false;

        bool checkRunsLoaded = false;

        try
        {
            await foreach (var (status, conclusion) in GetCheckRunsAsync(owner, repository, sha))
            {
                total++;
                if (status != "completed")
                {
                    pending = true;
                    continue;
                }

                if (conclusion is "success" or "neutral" or "skipped")
                {
                    passed++;
                }
                else
                {
                    failed = true;
                }
            }

            checkRunsLoaded = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to retrieve check runs for {Sha} in {Owner}/{Repo}", sha, owner, repository);
        }

        // Without the check runs the result would be misleading, so report the checks as unknown instead
        if (!checkRunsLoaded)
        {
            return (string.Empty, string.Empty);
        }

        try
        {
            // Older integrations report commit statuses instead of check runs
            var combined = await _client.Repository.Status.GetCombined(owner, repository, sha);
            foreach (var status in combined.Statuses)
            {
                total++;
                if (status.State.Value == CommitState.Success)
                {
                    passed++;
                }
                else if (status.State.Value == CommitState.Pending)
                {
                    pending = true;
                }
                else
                {
                    failed = true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to retrieve commit statuses for {Sha} in {Owner}/{Repo}", sha, owner, repository);
        }

        if (total == 0)
        {
            return (PullRequestChecksStatus.None, string.Empty);
        }

        string status2 = failed ? PullRequestChecksStatus.Failure : pending ? PullRequestChecksStatus.Pending : PullRequestChecksStatus.Success;
        return (status2, $"{passed}/{total}");
    }

    private async Task<(string Sha, string MergeableState)> GetPullRequestHeadAsync(string owner, string repository, int number)
    {
        try
        {
            // The list endpoint doesn't compute mergeability; only fetching a single pull request does
            var pr = await _client.PullRequest.Get(owner, repository, number);
            return (pr.Head.Sha, pr.MergeableState?.StringValue?.ToLowerInvariant() ?? string.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to retrieve pull request {Number} in {Owner}/{Repo}", number, owner, repository);
            return (string.Empty, string.Empty);
        }
    }
}
