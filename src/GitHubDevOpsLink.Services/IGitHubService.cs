using GitHubDevOpsLink.Services.Models;
using Octokit;

namespace GitHubDevOpsLink.Services;

public interface IGitHubService
{
    void SaveConfig(string token, string? organization, string[]? teamNames, string[]? topics, string[]? reviewTopics, string? workFolderPath, int? refreshIntervalMinutes);
    Task<bool> IsAuthenticatedAsync();
    Task<GitHubConnectionResult> ValidateConnectionAsync(string token, string? organization);
    Task<List<Repository>> GetRepositoriesAsync();

    // Reports repositories in batches as they are fetched. Returns false when a source couldn't be read, so the result is incomplete.
    Task<bool> StreamRepositoriesAsync(Func<IReadOnlyList<Repository>, Task> onBatch);
    Task<List<PullRequest>> GetPullRequestsAsync();

    // Reports each repository's open pull requests as soon as they are fetched, with the number of repositories done and in total.
    // Returns false when any repository couldn't be read, so the result is incomplete. The given repositories (for example the
    // cached ones) are used as they are; without them the repositories are looked up on GitHub first, which is slow.
    Task<bool> StreamPullRequestsAsync(IReadOnlyList<(long Id, string FullName)>? repositories, Func<IReadOnlyList<PullRequest>, int, int, Task> onRepositoryFetched);
    Task<Dictionary<long, PullRequestDetails>> GetPullRequestDetailsAsync(IEnumerable<PullRequestReference> pullRequests);
    Task<string> GetCurrentUserAsync();

    // Reads the notification inbox without changing it: nothing is marked as read. Read threads are included because the user
    // may have opened them on GitHub before this ran.
    Task<IReadOnlyList<PullRequestNotification>> GetPullRequestNotificationsAsync(DateTimeOffset since);

    Task<PullRequest> GetPullRequestAsync(string owner, string repository, int number);

    GitHubConfiguration? Configuration { get; }
}
