using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class GitHubRepoActionsPage : ListPage
{
    private readonly GitHubRepositoryEntity _repository;
    private readonly IRepositoryLauncher _launcher;
    private readonly ILocalRepositoryService _localRepositoryService;

    public GitHubRepoActionsPage(GitHubRepositoryEntity repository)
    {
        _repository = repository;
        _launcher = ServiceContainer.GetService<IRepositoryLauncher>();
        _localRepositoryService = ServiceContainer.GetService<ILocalRepositoryService>();
        Icon = IconHelpers.FromRelativePath("Assets\\StoreLogo.png");
        Title = repository.Name;
        Name = "Repo Actions";
    }

    // The commands start the work and return at once, so the palette stays responsive
    private static void RunInBackground(Func<Task<bool>> action, string failureMessage) =>
        _ = Task.Run(async () =>
        {
            bool success;
            try
            {
                success = await action();
            }
            catch (Exception)
            {
                success = false;
            }

            if (!success)
            {
                new ToastStatusMessage(failureMessage).Show();
            }
        });

    private void CloneInBackground(string workFolderPath)
    {
        new ToastStatusMessage($"Cloning {_repository.Name}... This may take a few minutes.").Show();

        _ = Task.Run(async () =>
        {
            string? clonedPath = null;
            try
            {
                clonedPath = await _localRepositoryService.CloneRepositoryAsync(
                    _repository.HtmlUrl + ".git",
                    workFolderPath,
                    _repository.Name,
                    _repository.Id);
            }
            catch (Exception)
            {
                // Reported below; the service logs the details
            }

            if (clonedPath != null)
            {
                // Available as soon as the page is shown again
                _repository.LocalPath = clonedPath;
                new ToastStatusMessage($"Successfully cloned to {clonedPath}! You can now open it locally.").Show();
            }
            else
            {
                new ToastStatusMessage($"Failed to clone {_repository.Name}. Check logs for details.").Show();
            }
        });
    }

    private static ListItem CreateLocalItem(string title, string subtitle, Func<Task<bool>> action, string failureMessage) =>
        new(new AnonymousCommand(() => RunInBackground(action, failureMessage))
        {
            Name = title,
            Result = CommandResult.KeepOpen()
        })
        {
            Title = title,
            Subtitle = subtitle
        };

    public override IListItem[] GetItems()
    {
        var items = new List<IListItem>();

        string? localPath = _repository.LocalPath;

        if (!string.IsNullOrWhiteSpace(localPath))
        {
            items.Add(CreateLocalItem(
                "Open in VS Code",
                $"Open locally at: {localPath}",
                () => _launcher.OpenInVSCodeAsync(localPath),
                "Failed to open in VS Code. Please ensure VS Code is installed and 'code' command is in PATH."));

            // Only show "Open in Visual Studio" if there's a solution file
            if (_launcher.HasSolutionFile(localPath))
            {
                items.Add(CreateLocalItem(
                    "Open in Visual Studio",
                    $"Open locally at: {localPath}",
                    () => _launcher.OpenInVisualStudioAsync(localPath),
                    "Failed to open in Visual Studio."));
            }

            items.Add(CreateLocalItem(
                "Open Folder in File Explorer",
                $"Browse files at: {localPath}",
                () => _launcher.OpenInFileExplorerAsync(localPath),
                "Failed to open in File Explorer."));

            items.Add(CreateLocalItem(
                "Open Folder in Terminal",
                $"Open command prompt at: {localPath}",
                () => _launcher.OpenInTerminalAsync(localPath),
                "Failed to open in Terminal."));
        }
        else
        {
            // Add clone option if work folder is configured
            var githubService = ServiceContainer.GetService<IGitHubService>();
            string? workFolderPath = githubService.Configuration?.WorkFolderPath;

            if (!string.IsNullOrWhiteSpace(workFolderPath))
            {
                items.Add(new ListItem(
                    new AnonymousCommand(() => CloneInBackground(workFolderPath))
                    {
                        Name = "Clone Repository",
                        Result = CommandResult.KeepOpen()
                    })
                {
                    Title = "Clone Repository",
                    Subtitle = $"Clone to: {workFolderPath}\\{_repository.Name}"
                });
            }
            else
            {
                items.Add(new ListItem(new NoOpCommand())
                {
                    Title = "Configure Work Folder",
                    Subtitle = "Set work folder path in GitHub configuration to enable cloning"
                });
            }
        }

        items.Add(new ListItem(new OpenUrlCommand(_repository.HtmlUrl))
        {
            Title = "Open Repository",
            Subtitle = "View repository in GitHub"
        });

        items.Add(new ListItem(new OpenUrlCommand(_repository.HtmlUrl.Replace("github.com", "github.dev")))
        {
            Title = "Open Repository in Web Editor",
            Subtitle = "Web based editor using github.dev"
        });

        items.Add(new ListItem(new GitHubRepoPullRequestsPage(_repository))
        {
            Title = "View Pull Requests",
            Subtitle = "See open pull requests for this repository"
        });

        items.Add(new ListItem(new GitHubRepoPipelinesPage(_repository))
        {
            Title = "View Azure DevOps Pipelines",
            Subtitle = "See pipelines that use this repository"
        });

        items.Add(new ListItem(new NoOpCommand())
        {
            Title = "Repository Information",
            Subtitle = _repository.Description ?? "No description available"
        });

        string visibility = _repository.Private ? "Private" : "Public";
        items.Add(
            new ListItem(new NoOpCommand())
            {
                Title = "Details",
                Subtitle = $"{visibility} | ⭐ {_repository.StargazersCount} stars | Language: {_repository.Language ?? "N/A"}"
            });

        return items.ToArray();
    }
}
