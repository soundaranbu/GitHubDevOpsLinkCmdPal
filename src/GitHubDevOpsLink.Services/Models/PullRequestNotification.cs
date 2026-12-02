namespace GitHubDevOpsLink.Services.Models;

public sealed record PullRequestNotification(string Owner, string Repository, int Number, DateTimeOffset UpdatedAt)
{
    public string RepositoryFullName => $"{Owner}/{Repository}";
}
