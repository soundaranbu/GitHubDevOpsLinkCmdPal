namespace GitHubDevOpsLink.Services.Models;

public sealed class GitHubConfiguration
{
    public string? Token { get; set; }

    public string? Organization { get; set; }

    public string[]? TeamNames { get; set; }

    public string[]? Topics { get; set; }

    // Repos with one of these topics also have their open pull requests listed under "PRs to review"
    public string[]? ReviewTopics { get; set; }

    public string? WorkFolderPath { get; set; }

    // Null means the default; 0 turns the periodic refresh off
    public int? RefreshIntervalMinutes { get; set; }

    public const int DefaultRefreshIntervalMinutes = 30;

    // GitHub rate-limits by token, and a full sync makes a request per repository
    public const int MinimumRefreshIntervalMinutes = 5;

    public TimeSpan? GetRefreshInterval() => (RefreshIntervalMinutes ?? DefaultRefreshIntervalMinutes) switch
    {
        <= 0 => null,
        var minutes => TimeSpan.FromMinutes(Math.Max(minutes, MinimumRefreshIntervalMinutes)),
    };
}
