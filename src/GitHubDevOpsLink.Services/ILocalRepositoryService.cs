using GitHubDevOpsLink.Services.Models;

namespace GitHubDevOpsLink.Services;

public interface ILocalRepositoryService
{
    Task ScanAndLinkRepositoriesAsync(string workFolderPath, string owner);
    Task<string?> GetLocalPathForRepositoryAsync(long repositoryId);
    Task<string?> CloneRepositoryAsync(string cloneUrl, string workFolderPath, string repositoryName, long repositoryId);
    Task<int> CleanupInvalidLinkedRepositoriesAsync(string owner);
}
