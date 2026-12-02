using GitHubDevOpsLink.Services.Data;
using GitHubDevOpsLink.Services.Models;
using Octokit;

namespace GitHubDevOpsLink.Services;

public sealed class GitHubCacheService(IDatabaseService databaseService) : IGitHubCacheService
{
    public async Task SaveRepositoriesAsync(IEnumerable<Repository> repositories, string userName)
    {
        await databaseService.SaveGitHubRepositoriesAsync(repositories, userName);
    }

    public async Task RemoveRepositoriesNotFetchedSinceAsync(string userName, DateTime since)
    {
        await databaseService.DeleteGitHubRepositoriesNotFetchedSinceAsync(userName, since);
    }

    public async Task<List<GitHubRepositoryEntity>> GetCachedRepositoriesAsync(string userName)
    {
        return await databaseService.GetGitHubRepositoriesAsync(userName);
    }

    public async Task<DateTime?> GetLastFetchTimeAsync(string userName)
    {
        return await databaseService.GetLastGitHubRepositoryFetchTimeAsync(userName);
    }

    public async Task ClearCacheAsync(string userName)
    {
        await databaseService.ClearGitHubRepositoriesAsync(userName);
    }

    public async Task SavePullRequestsAsync(IEnumerable<PullRequest> pullRequests, string userName, bool resetDetails = false)
    {
        await databaseService.SaveGitHubPullRequestsAsync(pullRequests, userName, resetDetails);
    }

    public async Task RemovePullRequestAsync(long pullRequestId)
    {
        await databaseService.DeleteGitHubPullRequestAsync(pullRequestId);
    }

    public async Task RemovePullRequestsNotFetchedSinceAsync(string userName, DateTime since)
    {
        await databaseService.DeleteGitHubPullRequestsNotFetchedSinceAsync(userName, since);
    }

    public async Task UpdatePullRequestDetailsAsync(IReadOnlyDictionary<long, PullRequestDetails> details)
    {
        await databaseService.UpdateGitHubPullRequestDetailsAsync(details);
    }

    public async Task<List<GitHubPullRequestEntity>> GetCachedPullRequestsAsync(string userName)
    {
        return await databaseService.GetGitHubPullRequestsAsync(userName);
    }

    public async Task<DateTime?> GetLastPullRequestFetchTimeAsync(string userName)
    {
        return await databaseService.GetLastGitHubPullRequestFetchTimeAsync(userName);
    }

    public async Task ClearPullRequestCacheAsync(string userName)
    {
        await databaseService.ClearGitHubPullRequestsAsync(userName);
    }
}
