using GitHubDevOpsLink.Services.Models;
using Octokit;

namespace GitHubDevOpsLink.Services.Data;

public interface IDatabaseService
{
    Task SaveGitHubRepositoriesAsync(IEnumerable<Repository> repositories, string owner);
    Task DeleteGitHubRepositoriesNotFetchedSinceAsync(string owner, DateTime since);
    Task<List<GitHubRepositoryEntity>> GetGitHubRepositoriesAsync(string owner);
    Task<List<GitHubRepositoryEntity>> GetAllGitHubRepositoriesAsync();
    Task<DateTime?> GetLastGitHubRepositoryFetchTimeAsync(string owner);
    Task ClearGitHubRepositoriesAsync(string owner);
    Task UpdateRepositoryLocalPathAsync(long repositoryId, string? localPath);
    Task<string?> GetRepositoryLocalPathAsync(long repositoryId);
    
    Task SaveGitHubPullRequestsAsync(IEnumerable<PullRequest> pullRequests, string owner, bool resetDetails = false);
    Task DeleteGitHubPullRequestAsync(long pullRequestId);
    Task DeleteGitHubPullRequestsNotFetchedSinceAsync(string owner, DateTime since);
    Task UpdateGitHubPullRequestDetailsAsync(IReadOnlyDictionary<long, PullRequestDetails> details);
    Task<List<GitHubPullRequestEntity>> GetGitHubPullRequestsAsync(string owner);
    Task<DateTime?> GetLastGitHubPullRequestFetchTimeAsync(string owner);
    Task ClearGitHubPullRequestsAsync(string owner);
    
    Task SaveAzureDevOpsPipelinesAsync(IEnumerable<PipelineViewModel> pipelines, string organization);
    Task DeleteAzureDevOpsPipelinesNotFetchedSinceAsync(string organization, IReadOnlyCollection<string> projects, DateTime since);
    Task<List<AzureDevOpsPipelineEntity>> GetAzureDevOpsPipelinesAsync(string organization, IReadOnlyCollection<string> projects);
    Task<List<AzureDevOpsPipelineEntity>> GetAzureDevOpsPipelinesByRepositoryAsync(string organization, IReadOnlyCollection<string> projects, string repositoryUrl);
    Task<DateTime?> GetLastAzureDevOpsPipelineFetchTimeAsync(string organization, IReadOnlyCollection<string> projects);
    Task ClearAzureDevOpsPipelinesAsync(string organization, IReadOnlyCollection<string> projects);

    // Removes every cached repository, pull request and pipeline
    Task ClearAllAsync();
}
