using System.Text.Json;
using GitHubDevOpsLink.Services.Models;
using Microsoft.Extensions.Logging;
using Octokit;

namespace GitHubDevOpsLink.Services;

// Loads the reviews, checks, mergeability and unresolved review threads of pull requests.
// Several of these calls aren't available through Octokit, so they use the REST and GraphQL APIs directly.
internal sealed class GitHubPullRequestDetailsClient(Func<GitHubClient> getClient, Func<string?> getToken, ILogger logger)
{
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
        string? token = getToken();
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
                logger.LogWarning("GraphQL returned no review threads for pull request {Number} in {Owner}/{Repo}", number, owner, repository);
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
            logger.LogWarning(ex, "Failed to retrieve review threads for pull request {Number} in {Owner}/{Repo}", number, owner, repository);
            return null;
        }
    }

    private async Task<(List<string> Approvers, List<string> ChangesRequestedBy)> GetReviewersAsync(string owner, string repository, int number)
    {
        try
        {
            var reviews = await getClient().PullRequest.Review.GetAll(owner, repository, number);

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
            logger.LogWarning(ex, "Failed to retrieve reviews for pull request {Number} in {Owner}/{Repo}", number, owner, repository);
            return ([], []);
        }
    }

    // Octokit's check run models throw on values it doesn't know (for example an 'enterprise' app owner), so the response is read as plain JSON
    private async IAsyncEnumerable<(string Status, string? Conclusion)> GetCheckRunsAsync(string owner, string repository, string sha)
    {
        string? token = getToken();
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
            logger.LogWarning(ex, "Failed to retrieve check runs for {Sha} in {Owner}/{Repo}", sha, owner, repository);
        }

        // Without the check runs the result would be misleading, so report the checks as unknown instead
        if (!checkRunsLoaded)
        {
            return (string.Empty, string.Empty);
        }

        try
        {
            // Older integrations report commit statuses instead of check runs
            var combined = await getClient().Repository.Status.GetCombined(owner, repository, sha);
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
            logger.LogWarning(ex, "Failed to retrieve commit statuses for {Sha} in {Owner}/{Repo}", sha, owner, repository);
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
            var pr = await getClient().PullRequest.Get(owner, repository, number);
            return (pr.Head.Sha, pr.MergeableState?.StringValue?.ToLowerInvariant() ?? string.Empty);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to retrieve pull request {Number} in {Owner}/{Repo}", number, owner, repository);
            return (string.Empty, string.Empty);
        }
    }
}
