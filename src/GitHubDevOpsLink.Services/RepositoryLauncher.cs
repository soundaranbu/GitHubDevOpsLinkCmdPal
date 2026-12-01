using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GitHubDevOpsLink.Services;

// Opens a local repository folder in the tools installed on the machine.
public sealed class RepositoryLauncher(ILogger<RepositoryLauncher> logger) : IRepositoryLauncher
{
    public async Task<bool> OpenInVSCodeAsync(string localPath)
    {
        try
        {
            logger.LogInformation("Opening repository in VS Code: {LocalPath}", localPath);

            var startInfo = new ProcessStartInfo
            {
                FileName = "code",
                Arguments = $"\"{localPath}\"",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            var process = Process.Start(startInfo);
            if (process == null)
            {
                logger.LogWarning("Failed to start VS Code process");
                return false;
            }

            await Task.CompletedTask;
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error opening repository in VS Code: {LocalPath}", localPath);
            return false;
        }
    }

    public async Task<bool> OpenInVisualStudioAsync(string localPath)
    {
        try
        {
            logger.LogInformation("Opening repository in Visual Studio: {LocalPath}", localPath);

            // Look for solution files (.sln and .slnx)
            var slnFiles = Directory.GetFiles(localPath, "*.sln", SearchOption.AllDirectories);
            var slnxFiles = Directory.GetFiles(localPath, "*.slnx", SearchOption.AllDirectories);
            
            string targetPath;
            if (slnxFiles.Length > 0)
            {
                // Prefer .slnx (newer Visual Studio solution format)
                targetPath = slnxFiles[0];
                logger.LogDebug("Found .slnx solution file: {SolutionFile}", targetPath);
            }
            else if (slnFiles.Length > 0)
            {
                // Fall back to .sln (classic solution format)
                targetPath = slnFiles[0];
                logger.LogDebug("Found .sln solution file: {SolutionFile}", targetPath);
            }
            else
            {
                // If no solution file, just open the folder
                targetPath = localPath;
                logger.LogDebug("No solution file found, opening folder");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = targetPath,
                UseShellExecute = true,
                CreateNoWindow = true
            };

            var process = Process.Start(startInfo);
            if (process == null)
            {
                logger.LogWarning("Failed to start Visual Studio process");
                return false;
            }

            await Task.CompletedTask;
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error opening repository in Visual Studio: {LocalPath}", localPath);
            return false;
        }
    }

    public bool HasSolutionFile(string localPath)
    {
        try
        {
            if (!Directory.Exists(localPath))
            {
                logger.LogDebug("Directory does not exist: {LocalPath}", localPath);
                return false;
            }

            // Check for .slnx files (newer format)
            var slnxFiles = Directory.GetFiles(localPath, "*.slnx", SearchOption.AllDirectories);
            if (slnxFiles.Length > 0)
            {
                logger.LogDebug("Found .slnx solution file in: {LocalPath}", localPath);
                return true;
            }

            // Check for .sln files (classic format)
            var slnFiles = Directory.GetFiles(localPath, "*.sln", SearchOption.AllDirectories);
            if (slnFiles.Length > 0)
            {
                logger.LogDebug("Found .sln solution file in: {LocalPath}", localPath);
                return true;
            }

            logger.LogDebug("No solution files found in: {LocalPath}", localPath);
            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error checking for solution file in: {LocalPath}", localPath);
            return false;
        }
    }

    public async Task<bool> OpenInFileExplorerAsync(string localPath)
    {
        try
        {
            logger.LogInformation("Opening folder in File Explorer: {LocalPath}", localPath);

            if (!Directory.Exists(localPath))
            {
                logger.LogWarning("Directory does not exist: {LocalPath}", localPath);
                return false;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{localPath}\"",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            var process = Process.Start(startInfo);
            if (process == null)
            {
                logger.LogWarning("Failed to start File Explorer process");
                return false;
            }

            await Task.CompletedTask;
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error opening folder in File Explorer: {LocalPath}", localPath);
            return false;
        }
    }

    public async Task<bool> OpenInTerminalAsync(string localPath)
    {
        try
        {
            logger.LogInformation("Opening folder in Terminal: {LocalPath}", localPath);

            if (!Directory.Exists(localPath))
            {
                logger.LogWarning("Directory does not exist: {LocalPath}", localPath);
                return false;
            }

            // Use Windows Terminal if available, otherwise fall back to PowerShell
            var startInfo = new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"-d \"{localPath}\"",
                UseShellExecute = true,
                CreateNoWindow = true
            };

            try
            {
                var process = Process.Start(startInfo);
                if (process != null)
                {
                    logger.LogDebug("Opened in Windows Terminal");
                    await Task.CompletedTask;
                    return true;
                }
            }
            catch
            {
                logger.LogDebug("Windows Terminal not available, falling back to PowerShell");
            }

            // Fallback to PowerShell
            startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoExit -Command \"cd '{localPath}'\"",
                UseShellExecute = true,
                CreateNoWindow = false
            };

            var psProcess = Process.Start(startInfo);
            if (psProcess == null)
            {
                logger.LogWarning("Failed to start PowerShell process");
                return false;
            }

            logger.LogDebug("Opened in PowerShell");
            await Task.CompletedTask;
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error opening folder in Terminal: {LocalPath}", localPath);
            return false;
        }
    }
}
