using GitHubDevOpsLink.Services.Models;
using Octokit;

namespace GitHubDevOpsLink.Services;

public interface IGitHubCacheService
{
    Task SaveRepositoriesAsync(IEnumerable<Repository> repositories, string userName);
    Task RemoveRepositoriesNotFetchedSinceAsync(string userName, DateTime since);
    Task<List<GitHubRepositoryEntity>> GetCachedRepositoriesAsync(string userName);
    Task<DateTime?> GetLastFetchTimeAsync(string userName);
    Task ClearCacheAsync(string userName);
    
    Task SavePullRequestsAsync(IEnumerable<PullRequest> pullRequests, string userName, bool resetDetails = false);
    Task RemovePullRequestAsync(long pullRequestId);
    Task RemovePullRequestsNotFetchedSinceAsync(string userName, DateTime since);
    Task UpdatePullRequestDetailsAsync(IReadOnlyDictionary<long, PullRequestDetails> details);
    Task<List<GitHubPullRequestEntity>> GetCachedPullRequestsAsync(string userName);
    Task<DateTime?> GetLastPullRequestFetchTimeAsync(string userName);
    Task ClearPullRequestCacheAsync(string userName);
}
