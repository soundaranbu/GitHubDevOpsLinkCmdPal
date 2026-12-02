namespace GitHubDevOpsLink.Services.Models;

public class GitHubPullRequestEntity
{
    public int Id { get; set; }
    public long Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string HtmlUrl { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string RepositoryName { get; set; } = string.Empty;
    public string RepositoryFullName { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public bool IsDraft { get; set; }
    public string Owner { get; set; } = string.Empty;
    public DateTime LastFetchedAt { get; set; }

    // Topics of the repository, comma separated
    public string Topics { get; set; } = string.Empty;

    // Logins, comma separated
    public string Assignees { get; set; } = string.Empty;
    public string RequestedReviewers { get; set; } = string.Empty;

    // Review, check and merge details; empty when they haven't been fetched
    public string Approvers { get; set; } = string.Empty;
    public string ChangesRequestedBy { get; set; } = string.Empty;
    public string ChecksStatus { get; set; } = string.Empty;
    public string ChecksSummary { get; set; } = string.Empty;
    public string MergeableState { get; set; } = string.Empty;

    // Number of unresolved review threads; empty when unknown
    public string UnresolvedThreads { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public IReadOnlyList<string> TopicList =>
        Topics.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
