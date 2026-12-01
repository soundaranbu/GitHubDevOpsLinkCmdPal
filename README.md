# GitHub and DevOps Link

A PowerToys Command Palette extension that provides quick access to your GitHub repositories, pull requests, and Azure DevOps pipelines. This extension extends the capabilities of PowerToys Command Palette, allowing you to search and manage your development resources directly from the Command Palette interface.

## Features

### GitHub Integration

- **Repository Browser**: View your GitHub repositories, filtered by organization, teams and topics, grouped and searchable
- **Pull Request Viewer**: Open pull requests across your repositories, grouped by repository, with search and a topic filter
  - Views for **PRs created by me**, **assigned to me** and **awaiting my review**
  - Status at a glance: approvals, requested changes, check results, mergeability (clean, conflicts, blocked, behind) and unresolved review threads
  - **Review topics**: also list other people's pull requests from repositories with certain topics under "PRs to review"
- **Repository Actions**:
  - Open the repository in GitHub or github.dev (web editor)
  - View the pull requests and the Azure DevOps pipelines of a repository
  - **Clone** the repository into your work folder
  - Open a local clone in **VS Code**, **Visual Studio** (when it has a solution), **File Explorer** or **Terminal**
  - See repository details (visibility, stars, language)
- **Local repositories**: Set a work folder and use **Refresh Local Repositories** to find existing clones and link them to their GitHub repositories
- **Connection check**: **Validate Connection** in the GitHub configuration verifies the token and its scopes before you save

### Azure DevOps Integration

- **Pipeline Browser**: View the pipelines of one or more Azure DevOps projects, grouped by repository and searchable, optionally limited to certain paths
- **Pipeline Actions**:
  - Open the pipeline definition in Azure DevOps
  - Open the source repository
  - View the latest build result
  - See pipeline details and paths

### Dock

Pin any of these to the Command Palette dock to get a live count:

- GitHub repositories
- GitHub pull requests
- PRs created by me, assigned to me and awaiting my review
- Azure DevOps pipelines

Counts refresh every 2 minutes from the local cache and only call the remote APIs when the cache is empty.

### Caching and Refresh

- Data is cached in a local SQLite database and shown immediately, even offline
- When the cache is empty, data loads in the background and appears as it arrives, with progress shown in the list
- **Refresh** actions update the data while the cached items stay on screen; each page also has a **Clear Cache** action, and there is a top-level **Clear Cache** command for everything
- Reviews, checks and merge state are loaded in the background for the pull requests you created, are assigned to or have to review

### User Experience

- Quick access via PowerToys Command Palette (default: **Win+Alt+Space**)
- Mouse and keyboard navigation support
- Toast messages and a loading indicator for refreshes, clones and scans
- Access tokens are encrypted on disk (Windows DPAPI, bound to your Windows account)
- Customizable keyboard shortcuts through Command Palette settings

## Installation

### Prerequisites

**PowerToys Command Palette must be installed and running** for this extension to work. Install PowerToys from:
- [Microsoft PowerToys Official Page](https://learn.microsoft.com/en-us/windows/powertoys/install)
- [GitHub Releases](https://github.com/microsoft/PowerToys/releases)

After installing PowerToys, enable Command Palette in PowerToys Settings.

### Method 1: Deploy and Test in Debug Mode (Visual Studio)

For development and testing:

1. **Enable Developer Mode on Windows**:
   - Open Windows Settings > Privacy & Security > For developers
   - Enable **Developer Mode**
   - This is required for deploying packaged applications from Visual Studio

2. **Open the Solution**:
   - Open `GithubDevOpsLink.slnx` in Visual Studio
   - Ensure you have the following workloads installed:
     - C# development workload
     - Windows application development workload

3. **Configure Platform**:
   - Select the appropriate platform configuration (x64 or ARM64) from the toolbar
   - Do **NOT** select "Unpackaged" configuration

4. **Deploy the Extension**:
   - Right-click the `GitHubDevOpsLink` project in Solution Explorer
   - Select **Deploy**
   - ⚠️ **Important**: Just building the project is **not** sufficient - you must deploy it
   - Deploying registers the package with Windows and makes it discoverable by Command Palette

5. **Load the Extension in Command Palette**:
   - Open PowerToys Command Palette (**Win+Alt+Space**)
   - Type `Reload` and select **Reload Command Palette Extension**
   - Your extension should now appear in the Command Palette

6. **Test Your Extension**:
   - In Command Palette, type "GitHub" or "DevOps" to access your extension commands
   - The extension will appear at the bottom of the command list

7. **Making Changes**:
   - After making code changes, rebuild and redeploy the project
   - Run the **Reload** command in Command Palette to refresh the extension
   - Command Palette does not automatically detect package changes

> **Tip**: When debugging, always use **Deploy** rather than **Start** or **Run**. The "Run Unpackaged" option will not properly register the extension with Command Palette.

### Method 2: Build and Install from Source (Release Mode)

1. Open `GithubDevOpsLink.slnx` in Visual Studio
2. Select **Release** configuration and appropriate platform (x64 or ARM64)
3. Right-click the `GitHubDevOpsLink` project and select **Deploy**
4. Alternatively, build the project in Release mode and run the generated setup file from `setup-x64.iss` or `setup-arm64.iss`

## Configuration

### First Time Setup

#### GitHub Configuration

1. Open PowerToys Command Palette (default: **Win+Alt+Space**)
2. Type "GitHub" and select **GitHub Repositories** (or **GitHub Pull Requests**)
3. Select **Configure GitHub**
4. Provide the following:
   - **Personal Access Token (PAT)**: Generate a classic token at <https://github.com/settings/tokens>
     - Required scopes: `repo`, `read:org`
   - **Organization** (optional): Filter repositories by organization
   - **Team Names** (optional): Filter repositories by team membership (comma-separated)
   - **Topics** (optional): Filter repositories by topics (comma-separated)
   - **Review Topics** (optional): Open pull requests from others in repositories with these topics are added to "PRs to review"
   - **Work Folder Path** (optional): The folder where your repositories are cloned. Enables cloning and opening repositories locally
5. Select **Validate Connection** to check the token and its scopes, then **Save**

#### Azure DevOps Configuration

1. Open PowerToys Command Palette (**Win+Alt+Space**)
2. Type "DevOps" and select **Azure DevOps Pipelines**
3. Select **Configure Azure DevOps**
4. Provide the following:
   - **Organization**: Your Azure DevOps organization name (e.g., from `https://dev.azure.com/YOUR_ORG`)
   - **Projects**: One or more project names, comma-separated (e.g. `ProjectA,ProjectB`). Pipelines of all listed projects are shown together
   - **Personal Access Token (PAT)**: Generate one at `https://dev.azure.com/YOUR_ORG/_usersSettings/tokens`
     - Required scopes: `Build (Read)`, `Project and Team (Read)`
   - **Paths** (optional): Only show pipelines under these folders (comma-separated)
5. Save your configuration

## Usage

### Accessing GitHub Repositories

1. Open Command Palette (**Win+Alt+Space**)
2. Type "GitHub Repositories" or simply "github"
3. Browse your repositories, or type to search
4. Select a repository to see available actions:
   - Open in GitHub or github.dev
   - Clone it, or open the local clone in VS Code, Visual Studio, File Explorer or Terminal
   - View pull requests
   - View related pipelines

Use **Refresh Local Repositories** to link repositories you already cloned into the work folder, and **Refresh Remote Repositories** to update the list from GitHub.

### Viewing Pull Requests

1. Open Command Palette
2. Type "GitHub Pull Requests" or "pr"
3. Browse the open pull requests grouped by repository; type to search or use the topic filter
4. Select a pull request to open it in GitHub

Each pull request shows its author, approvers, reviewers who requested changes and last update, with tags for check results, mergeability and unresolved review threads.

Pin **PRs created by me**, **PRs assigned to me** or **PRs to review** to the dock for a live count that opens the matching view.

### Accessing Azure DevOps Pipelines

1. Open Command Palette
2. Type "Azure DevOps Pipelines" or "pipelines"
3. Browse your pipelines grouped by repository, or type to search
4. Select a pipeline to see available actions:
   - Open pipeline definition
   - Open source repository
   - View latest build results

### Tips

- Cached data is shown immediately; use the **Refresh** item at the top of a list to update it
- The refresh item shows how fresh the cache is and the progress of a running load
- **Clear Cache** (per page, or the top-level command) removes cached data so it is fetched again; clearing repositories also removes local repository links
- Review, check and merge details are only loaded for pull requests you created, are assigned to or have to review
- Dock counts come from the local cache and refresh every 2 minutes

## Data Storage

The extension stores its data in `%APPDATA%\GitHubDevOpsLink\`. For the packaged extension Windows redirects this into the package folder
(`%LOCALAPPDATA%\Packages\GitHubDevOpsLink_[random]\LocalCache\Roaming\GitHubDevOpsLink\`). In Debug builds the **View App Data Folders** command shows the exact locations.

The folder contains:

- `github-config.json` and `azuredevops-config.json`: your settings. The access tokens in them are encrypted with Windows DPAPI, so they can only be read by your Windows account on this machine. Re-enter the token if you copy the files elsewhere
- `githubdevopslink.db`: the SQLite cache of repositories, pull requests and pipelines
- `logs\`: daily log files, kept for 7 days

## Troubleshooting

### Extension not appearing in Command Palette

- Verify PowerToys is installed and Command Palette is enabled in PowerToys Settings
- Ensure PowerToys is running (check system tray for PowerToys icon)
- Verify the extension is installed: Check Windows Settings > Apps
- Restart PowerToys from the system tray menu
- Re-register the extension by reinstalling the MSIX package
- Check Command Palette settings to ensure the extension is not disabled

### No repositories/pipelines showing

- Verify your Personal Access Token is valid
- Check token scopes/permissions; use **Validate Connection** in the GitHub configuration
- Ensure you have access to the configured organization/project
- Try the "Configure" option to update your settings
- If the token can no longer be decrypted (for example after copying the config to another machine), enter it again

### Data not refreshing

- Use the **Refresh** item at the top of the list
- Use **Clear Cache** if the cached data looks wrong
- Check your internet connection
- Verify your PAT hasn't expired

### Clone or "open in" actions fail

- Set the **Work Folder Path** in the GitHub configuration to enable cloning
- VS Code must be installed with the `code` command on your PATH
- Check the logs for details

## Requirements

- Windows 10 version 19041 (20H1) or higher
- **Microsoft PowerToys** with Command Palette enabled and running
- .NET 11 runtime (Windows App SDK)
- Internet connection for the first data fetch (cached data works offline)

### About PowerToys Command Palette

PowerToys Command Palette is a quick launcher utility for Windows power users that provides access to commands, apps, and development tools from a single interface. This extension adds GitHub and Azure DevOps management capabilities to the Command Palette.

Learn more: [PowerToys Command Palette Documentation](https://learn.microsoft.com/en-us/windows/powertoys/command-palette/overview)

## Development

Built with:

- .NET 11
- [Microsoft.CommandPalette.Extensions SDK](https://learn.microsoft.com/en-us/windows/powertoys/command-palette/extensibility-overview) - PowerToys Command Palette extensibility framework
- Entity Framework Core for local caching
- Windows App SDK

### Project Layout

- `src/GitHubDevOpsLink` – the extension: list pages, dock bands and the Command Palette commands
- `src/GitHubDevOpsLink.Services` – GitHub and Azure DevOps clients, the SQLite cache, background sync and configuration storage
- `src/GitHubDevOpsLink.Console` – a small harness for trying the services outside Command Palette

### Building

```
dotnet build src/GithubDevOpsLink.slnx -p:Platform=x64
```

Use `ARM64` for ARM devices. The Windows 10 SDK (10.0.26100) is required. Warnings are treated as errors. See [AGENTS.md](AGENTS.md) for the coding conventions.

### Extension Architecture

This extension follows the PowerToys Command Palette extensibility model, implementing custom command providers to add GitHub and Azure DevOps functionality to the Command Palette. For more information on building Command Palette extensions, see the [official documentation](https://learn.microsoft.com/en-us/windows/powertoys/command-palette/samples).

## License

MIT

## Author

Soundar Anbalagan
