namespace GitHubDevOpsLink.Services;

public interface IRepositoryLauncher
{
    Task<bool> OpenInVSCodeAsync(string localPath);
    Task<bool> OpenInVisualStudioAsync(string localPath);
    bool HasSolutionFile(string localPath);
    Task<bool> OpenInFileExplorerAsync(string localPath);
    Task<bool> OpenInTerminalAsync(string localPath);
}
