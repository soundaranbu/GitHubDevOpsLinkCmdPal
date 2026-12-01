using GitHubDevOpsLink.Services.Models;
using Microsoft.TeamFoundation.Build.WebApi;

namespace GitHubDevOpsLink.Services;

public interface IAzureDevOpsService
{
    AzureDevOpsConfiguration? Configuration { get; }
    void SaveConfig(string organization, string project, string token);
    void SaveConfig(string organization, string project, string token, string[]? paths);
    bool IsConfigured();
    Task<bool> ValidateConnectionAsync();
    Task<List<BuildDefinitionReference>> GetPipelinesAsync();
    Task<List<Build>> GetRecentBuildsForPipelineAsync(int definitionId, int top = 5);
    Task<BuildDefinition?> GetPipelineDefinitionAsync(int definitionId);
    Task<List<PipelineViewModel>> GetPipelineViewModelsAsync();

    // Reports each pipeline with the number done and in total as soon as it is ready. Returns false when the list couldn't be read.
    Task<bool> StreamPipelineViewModelsAsync(Func<PipelineViewModel, int, int, Task> onPipeline);
    Task<List<PipelineViewModel>> GetPipelineViewModelsByRepositoryAsync(string repositoryUrl);
}
