namespace GitHubDevOpsLink.Services.Models;

// Data that the pull request list endpoint doesn't return and that needs extra API calls per pull request.
public sealed record PullRequestDetails(
    IReadOnlyList<string> Approvers,
    IReadOnlyList<string> ChangesRequestedBy,
    string ChecksStatus,
    string ChecksSummary,
    string MergeableState,
    int? UnresolvedThreads = null)
{
    public static PullRequestDetails Empty { get; } = new([], [], string.Empty, string.Empty, string.Empty);
}

public sealed record PullRequestReference(long Id, string Owner, string Repository, int Number);

public static class PullRequestChecksStatus
{
    public const string Success = "success";
    public const string Failure = "failure";
    public const string Pending = "pending";
    public const string None = "none";
}
