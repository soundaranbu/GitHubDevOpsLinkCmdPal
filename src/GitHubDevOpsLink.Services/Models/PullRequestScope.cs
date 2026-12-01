namespace GitHubDevOpsLink.Services.Models;

public enum PullRequestScope
{
    All,
    CreatedByMe,
    AssignedToMe,
    ReviewRequestedFromMe
}

public static class PullRequestScopeExtensions
{
    // reviewTopics widens ReviewRequestedFromMe to other people's pull requests in repos that have one of those topics
    public static bool Matches(this PullRequestScope scope, GitHubPullRequestEntity pr, string user, IReadOnlyCollection<string>? reviewTopics = null) => scope switch
    {
        PullRequestScope.CreatedByMe => IsLogin(pr.Author, user),
        PullRequestScope.AssignedToMe => ContainsLogin(pr.Assignees, user),
        PullRequestScope.ReviewRequestedFromMe => ContainsLogin(pr.RequestedReviewers, user) || InReviewTopics(pr, user, reviewTopics),
        _ => true
    };

    public static bool InvolvesUser(this GitHubPullRequestEntity pr, string user, IReadOnlyCollection<string>? reviewTopics = null) =>
        PullRequestScope.CreatedByMe.Matches(pr, user)
        || PullRequestScope.AssignedToMe.Matches(pr, user)
        || PullRequestScope.ReviewRequestedFromMe.Matches(pr, user, reviewTopics);

    private static bool InReviewTopics(GitHubPullRequestEntity pr, string user, IReadOnlyCollection<string>? reviewTopics) =>
        reviewTopics is { Count: > 0 }
        && !IsLogin(pr.Author, user)
        && pr.TopicList.Intersect(reviewTopics, StringComparer.OrdinalIgnoreCase).Any();

    public static string Describe(this PullRequestScope scope) => scope switch
    {
        PullRequestScope.CreatedByMe => "Created by me",
        PullRequestScope.AssignedToMe => "Assigned to me",
        PullRequestScope.ReviewRequestedFromMe => "Review requested from me",
        _ => "All"
    };

    private static bool IsLogin(string value, string user) =>
        string.Equals(value, user, StringComparison.OrdinalIgnoreCase);

    private static bool ContainsLogin(string logins, string user) =>
        logins.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
              .Any(l => IsLogin(l, user));
}
