using GitHubDevOpsLink.Dock;
using GitHubDevOpsLink.Pages;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink;

public partial class GitHubDevOpsLinkCommandsProvider : CommandProvider
{
    private const string ReposId = "GitHubDevOpsLink.dock.repos";
    private const string PullRequestsId = "GitHubDevOpsLink.dock.pullrequests";
    private const string PipelinesId = "GitHubDevOpsLink.dock.pipelines";
    private const string CreatedPullRequestsId = "GitHubDevOpsLink.dock.pullrequests.created";
    private const string AssignedPullRequestsId = "GitHubDevOpsLink.dock.pullrequests.assigned";
    private const string ReviewPullRequestsId = "GitHubDevOpsLink.dock.pullrequests.review";

    private readonly ICommandItem[] _commands;
    private ICommandItem[]? _dockBands;

    public GitHubDevOpsLinkCommandsProvider()
    {
        Id = "GitHubDevOpsLink";
        DisplayName = "GitHub & DevOps Link";
        Icon = IconHelpers.FromRelativePath("Assets\\StoreLogo.png");
        _commands = [
            // Same Ids as the dock bands: pinning one of these to the dock adds the matching count band.
            new CommandItem(new GitHubReposPage { Id = ReposId }) { Title = "GitHub Repositories" },
            new CommandItem(new GitHubPullRequestsPage { Id = PullRequestsId }) { Title = "GitHub Pull Requests" },
            new CommandItem(new DevOpsPipelinesPage { Id = PipelinesId }) { Title = "Azure DevOps Pipelines" },
            new CommandItem(new ClearCacheCommand(CacheKind.All)) { Title = ClearCacheCommand.Title(CacheKind.All), Subtitle = ClearCacheCommand.Subtitle(CacheKind.All) },
            #if DEBUG
            new CommandItem(new AppDataFolderPage()) { Title = "View App Data Folders" },
            #endif
        ];
    }

    public override ICommandItem[] TopLevelCommands()
    {
        return _commands;
    }

    // Bands are created once so their refresh timers aren't duplicated if the host asks again.
    public override ICommandItem[]? GetDockBands()
    {
        return _dockBands ??=
        [
            CreateBand(
                ReposId,
                "GitHub repositories",
                new CountDockItem(new GitHubReposPage { Id = ReposId }, "Repositories", PageIcons.Repositories, DockCountLoaders.LoadGitHubRepositoriesAsync)),
            CreateBand(
                PullRequestsId,
                "GitHub pull requests",
                new CountDockItem(new GitHubPullRequestsPage { Id = PullRequestsId }, "Pull requests", PageIcons.PullRequests, DockCountLoaders.LoadGitHubPullRequestsAsync)),
            CreateBand(
                CreatedPullRequestsId,
                "GitHub PRs created by me",
                CreatePullRequestItem(CreatedPullRequestsId, PullRequestScope.CreatedByMe, "PRs created by me")),
            CreateBand(
                AssignedPullRequestsId,
                "GitHub PRs assigned to me",
                CreatePullRequestItem(AssignedPullRequestsId, PullRequestScope.AssignedToMe, "PRs assigned to me")),
            CreateBand(
                ReviewPullRequestsId,
                "GitHub PRs awaiting my review",
                CreatePullRequestItem(ReviewPullRequestsId, PullRequestScope.ReviewRequestedFromMe, "PRs to review")),
            CreateBand(
                PipelinesId,
                "Azure DevOps pipelines",
                new CountDockItem(new DevOpsPipelinesPage { Id = PipelinesId }, "Pipelines", PageIcons.Pipelines, DockCountLoaders.LoadAzureDevOpsPipelinesAsync)),
        ];
    }

    private static CountDockItem CreatePullRequestItem(string id, PullRequestScope scope, string label)
    {
        return new CountDockItem(
            new GitHubPullRequestsPage(scope) { Id = id },
            label,
            PageIcons.ForScope(scope),
            allowRemoteFetch => DockCountLoaders.LoadGitHubPullRequestsAsync(allowRemoteFetch, scope));
    }

    private static WrappedDockItem CreateBand(string id, string title, CountDockItem item)
    {
        return new WrappedDockItem([item], id, title);
    }
}
