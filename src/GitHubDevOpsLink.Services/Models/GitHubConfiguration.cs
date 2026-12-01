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
}
