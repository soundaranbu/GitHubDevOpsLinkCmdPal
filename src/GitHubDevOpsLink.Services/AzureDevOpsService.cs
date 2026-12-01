using GitHubDevOpsLink.Services.Models;
using Microsoft.Extensions.Logging;
using Microsoft.TeamFoundation.Build.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using System.Text.Json;
using AzureDevOpsJsonContext = GitHubDevOpsLink.Services.Models.AzureDevOpsJsonContext;

namespace GitHubDevOpsLink.Services;

public sealed class AzureDevOpsService : IAzureDevOpsService, IDisposable
{
    private readonly ILogger<AzureDevOpsService> _logger;
    private VssConnection? _connection;
    private AzureDevOpsConfiguration? _config;
    private readonly ConfigFileStore<AzureDevOpsConfiguration> _configStore;

    public AzureDevOpsService(ILogger<AzureDevOpsService> logger)
    {
        _logger = logger;
        _configStore = new ConfigFileStore<AzureDevOpsConfiguration>(
            "Azure DevOps",
            AppDataPathManager.GetAzureDevOpsConfigPath,
            AzureDevOpsJsonContext.Default.AzureDevOpsConfiguration,
            c => c.Token,
            (c, token) => new AzureDevOpsConfiguration
            {
                Organization = c.Organization,
                Project = c.Project,
                Token = token,
                Paths = c.Paths
            },
            logger);
        _config = LoadConfiguration();
        _connection = InitializeConnection();
        _logger.LogDebug("AzureDevOpsService initialized");
    }

    public AzureDevOpsConfiguration? Configuration => _config;

    private AzureDevOpsConfiguration? LoadConfiguration() => _configStore.Load();

    public void SaveConfig(
        string organization,
        string projects,
        string token)
    {
        _logger.LogInformation("Saving Azure DevOps configuration - Organization: {Organization}, Projects: {Projects}", organization, projects);
        SaveConfig(
            organization,
            projects,
            token,
            null);
    }

    public void SaveConfig(
        string organization,
        string projects,
        string token,
        string[]? paths)
    {
        _logger.LogInformation("Saving Azure DevOps configuration - Organization: {Organization}, Projects: {Projects}, Paths: {PathCount}",
            organization, projects, paths?.Length ?? 0);

        try
        {
            _configStore.Save(new AzureDevOpsConfiguration
            {
                Organization = organization,
                Project = string.Join(",", AzureDevOpsConfiguration.ParseProjects(projects)),
                Token = token,
                Paths = paths
            });

            _logger.LogInformation("Azure DevOps configuration saved successfully to {ConfigPath}", AppDataPathManager.GetAzureDevOpsConfigPath());

            _config = LoadConfiguration();
            _connection?.Dispose();
            _connection = InitializeConnection();

            // An empty cache may be loaded again with the new settings
            PipelineSync.ResetCompleted();

            _logger.LogDebug("Azure DevOps configuration and connection reinitialized");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save Azure DevOps configuration");
            throw;
        }
    }

    private VssConnection? InitializeConnection()
    {
        _logger.LogDebug("Initializing Azure DevOps connection");

        if (_config == null || string.IsNullOrEmpty(_config.Organization) || string.IsNullOrEmpty(_config.Token))
        {
            _logger.LogWarning("Cannot create Azure DevOps connection - Configuration, organization or token is missing");
            return null;
        }

        try
        {
            var credentials = new VssBasicCredential(string.Empty, _config.Token);
            var uri = new Uri($"https://dev.azure.com/{_config.Organization}");
            var connection = new VssConnection(uri, credentials);

            _logger.LogInformation("Azure DevOps connection created successfully for organization {Organization}", _config.Organization);
            return connection;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create Azure DevOps connection for organization {Organization}", _config.Organization);
            return null;
        }
    }

    public bool IsConfigured()
    {
        _logger.LogDebug("Checking if Azure DevOps is configured");

        bool isConfigured = _config != null &&
               !string.IsNullOrEmpty(_config.Organization) &&
               _config.ProjectNames.Length > 0 &&
               !string.IsNullOrEmpty(_config.Token);

        _logger.LogDebug("Azure DevOps configuration check result: {IsConfigured}", isConfigured);
        return isConfigured;
    }

    public async Task<bool> ValidateConnectionAsync()
    {
        _logger.LogInformation("Validating Azure DevOps connection");

        try
        {
            if (_connection == null)
            {
                _logger.LogWarning("Connection validation failed - No connection available");
                return false;
            }

            var buildClient = await _connection.GetClientAsync<BuildHttpClient>();
            bool isValid = buildClient != null;

            _logger.LogInformation("Azure DevOps connection validation result: {IsValid}", isValid);
            return isValid;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to validate Azure DevOps connection");
            return false;
        }
    }

    public async Task<List<BuildDefinitionReference>> GetPipelinesAsync(string project)
    {
        var (_, pipelines) = await TryGetPipelinesAsync(project);
        return pipelines;
    }

    // Succeeded is false when the pipelines of the project couldn't be read, which an empty list alone can't tell
    private async Task<(bool Succeeded, List<BuildDefinitionReference> Pipelines)> TryGetPipelinesAsync(string project)
    {
        _logger.LogInformation("Getting Azure DevOps pipelines of project {Project}", project);
        var pipelines = new List<BuildDefinitionReference>();

        try
        {
            if (_connection == null || _config == null || string.IsNullOrEmpty(project))
            {
                _logger.LogWarning("Cannot get pipelines - Connection is null or project is not set");
                return (false, pipelines);
            }

            var buildClient = await _connection.GetClientAsync<BuildHttpClient>();
            var definitions = await buildClient.GetDefinitionsAsync(project);

            _logger.LogDebug("Retrieved {Count} pipeline definitions from project {Project}", definitions.Count, project);

            if (_config.Paths is { Length: > 0 })
            {
                _logger.LogDebug("Filtering pipelines by {PathCount} configured paths", _config.Paths.Length);

                var filteredDefinitions = definitions.Where(d =>
                {
                    string pipelinePath = d.Path ?? "\\";
                    return _config.Paths.Any(configPath =>
                    {
                        // Normalize paths to use backslashes (Azure DevOps uses backslashes)
                        string normalizedPipelinePath = pipelinePath.Replace("/", "\\");
                        string normalizedConfigPath = configPath.Replace("/", "\\");

                        return normalizedPipelinePath.Equals(normalizedConfigPath, StringComparison.OrdinalIgnoreCase) ||
                               normalizedPipelinePath.StartsWith(normalizedConfigPath + "\\", StringComparison.OrdinalIgnoreCase);
                    });
                });
                pipelines.AddRange(filteredDefinitions);

                _logger.LogInformation("Filtered to {Count} pipelines matching configured paths", pipelines.Count);
            }
            else
            {
                pipelines.AddRange(definitions);
                _logger.LogInformation("No path filter configured, returning all {Count} pipelines", pipelines.Count);
            }

            return (true, pipelines);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get Azure DevOps pipelines of project {Project}", project);
            return (false, pipelines);
        }
    }

    public async Task<List<Build>> GetRecentBuildsForPipelineAsync(string project, int definitionId, int top = 5)
    {
        _logger.LogDebug("Getting recent builds for pipeline {DefinitionId} in {Project}, top {Top}", definitionId, project, top);
        var builds = new List<Build>();

        try
        {
            if (_connection == null || string.IsNullOrEmpty(project))
            {
                _logger.LogWarning("Cannot get recent builds - Connection is null or project is not set");
                return builds;
            }

            var buildClient = await _connection.GetClientAsync<BuildHttpClient>();
            var recentBuilds = await buildClient.GetBuildsAsync(
                project,
                [definitionId],
                top: top);

            builds.AddRange(recentBuilds);

            _logger.LogDebug("Retrieved {Count} recent builds for pipeline {DefinitionId}", builds.Count, definitionId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get recent builds for pipeline {DefinitionId}", definitionId);
        }

        return builds;
    }

    public async Task<BuildDefinition?> GetPipelineDefinitionAsync(string project, int definitionId)
    {
        _logger.LogDebug("Getting pipeline definition for {DefinitionId} in {Project}", definitionId, project);

        try
        {
            if (_connection == null || string.IsNullOrEmpty(project))
            {
                _logger.LogWarning("Cannot get pipeline definition - Connection is null or project is not set");
                return null;
            }

            var buildClient = await _connection.GetClientAsync<BuildHttpClient>();
            var definition = await buildClient.GetDefinitionAsync(project, definitionId);

            _logger.LogDebug("Successfully retrieved pipeline definition for {DefinitionId}", definitionId);
            return definition;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get pipeline definition for {DefinitionId}", definitionId);
            return null;
        }
    }

    public async Task<List<PipelineViewModel>> GetPipelineViewModelsAsync()
    {
        var viewModels = new List<PipelineViewModel>();

        await StreamPipelineViewModelsAsync((viewModel, _, _) =>
        {
            viewModels.Add(viewModel);
            return Task.CompletedTask;
        });

        return viewModels;
    }

    public async Task<bool> StreamPipelineViewModelsAsync(Func<PipelineViewModel, int, int, Task> onPipeline)
    {
        _logger.LogInformation("Getting pipeline view models");
        bool complete = true;
        int count = 0;

        try
        {
            // All definitions are listed first so the progress can show the total over every project
            var pipelines = new List<(string Project, BuildDefinitionReference Definition)>();
            foreach (string project in _config?.ProjectNames ?? [])
            {
                var (succeeded, definitions) = await TryGetPipelinesAsync(project);
                complete &= succeeded;
                pipelines.AddRange(definitions.Select(definition => (project, definition)));
            }

            _logger.LogDebug("Processing {Count} pipelines to create view models", pipelines.Count);

            for (int index = 0; index < pipelines.Count; index++)
            {
                var (project, pipeline) = pipelines[index];
                string pipelineName = pipeline.Name ?? "Unknown Pipeline";
                string path = pipeline.Path ?? "\\";
                string queueStatus = pipeline.QueueStatus.ToString();
                int id = pipeline.Id;
                int? lastBuildId = null;

                string repositoryUrl = string.Empty;
                try
                {
                    var definition = await GetPipelineDefinitionAsync(project, id);

                    if (definition?.Repository != null)
                    {
                        repositoryUrl = definition.Repository.Url?.ToString() ?? string.Empty;

                        if (repositoryUrl.StartsWith("https://api.github.com/repos/", StringComparison.OrdinalIgnoreCase))
                        {
                            repositoryUrl = repositoryUrl.Replace("https://api.github.com/repos/", "https://github.com/", StringComparison.OrdinalIgnoreCase);
                            _logger.LogDebug("Normalized GitHub repository URL for pipeline {PipelineId}: {RepositoryUrl}", id, repositoryUrl);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to get repository info for pipeline {PipelineId}", id);
                }

                string subtitle = $"ID: {id} | Status: {queueStatus}";

                try
                {
                    var recentBuilds = await GetRecentBuildsForPipelineAsync(project, id, 1);

                    if (recentBuilds.Count > 0)
                    {
                        var latestBuild = recentBuilds[0];
                        lastBuildId = latestBuild.Id;
                        string buildStatus = latestBuild.Status?.ToString() ?? "Unknown";
                        string buildResult = latestBuild.Result?.ToString() ?? "N/A";

                        subtitle = buildStatus == "Completed" ? $"{buildResult} | Build #{latestBuild.BuildNumber}" : $"{buildStatus} | Build #{latestBuild.BuildNumber}";

                        _logger.LogDebug("Pipeline {PipelineId} latest build: {BuildStatus} - {BuildResult}", id, buildStatus, buildResult);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to get build info for pipeline {PipelineId}", id);
                }

                count++;
                await onPipeline(
                    new PipelineViewModel
                    {
                        Name = pipelineName,
                        Subtitle = subtitle,
                        Project = project,
                        Id = id,
                        RepositoryUrl = string.IsNullOrEmpty(repositoryUrl) ? null : repositoryUrl,
                        Path = path,
                        LastBuildId = lastBuildId
                    },
                    index + 1,
                    pipelines.Count);
            }

            _logger.LogInformation("Successfully created {Count} pipeline view models", count);
            return complete;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get pipeline view models");
            return false;
        }
    }

    public async Task<List<PipelineViewModel>> GetPipelineViewModelsByRepositoryAsync(string repositoryUrl)
    {
        _logger.LogInformation("Getting pipeline view models for repository {RepositoryUrl}", repositoryUrl);

        var allPipelines = await GetPipelineViewModelsAsync();

        string normalizedRepoUrl = NormalizeRepositoryUrl(repositoryUrl);
        _logger.LogDebug("Normalized repository URL: {NormalizedUrl}", normalizedRepoUrl);

        var matchingPipelines = allPipelines
                                .Where(p => !string.IsNullOrEmpty(p.RepositoryUrl) &&
                                            NormalizeRepositoryUrl(p.RepositoryUrl)
                                                .Equals(normalizedRepoUrl, StringComparison.OrdinalIgnoreCase))
                                .ToList();

        _logger.LogInformation("Found {Count} pipelines matching repository {RepositoryUrl}", matchingPipelines.Count, repositoryUrl);
        return matchingPipelines;
    }

    private static string NormalizeRepositoryUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return string.Empty;
        }

        string normalized = url.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? url.Substring(0, url.Length - 4)
            : url;

        normalized = normalized.TrimEnd('/');

        return normalized.ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_connection == null)
        {
            return;
        }

        _logger.LogDebug("Disposing Azure DevOps connection");
        _connection.Dispose();
        _connection = null;
    }
}
