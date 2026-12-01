using GitHubDevOpsLink.Services.Models;
using Microsoft.TeamFoundation.Build.WebApi;

namespace GitHubDevOpsLink.Services;

public interface IAzureDevOpsService
{
    AzureDevOpsConfiguration? Configuration { get; }
    void SaveConfig(string organization, string projects, string token);
    // projects is one or more project names, comma separated
    void SaveConfig(string organization, string projects, string token, string[]? paths);
    bool IsConfigured();
    Task<bool> ValidateConnectionAsync();
    Task<List<BuildDefinitionReference>> GetPipelinesAsync(string project);
    Task<List<Build>> GetRecentBuildsForPipelineAsync(string project, int definitionId, int top = 5);
    Task<BuildDefinition?> GetPipelineDefinitionAsync(string project, int definitionId);
    Task<List<PipelineViewModel>> GetPipelineViewModelsAsync();

    // Reports each pipeline with the number done and in total as soon as it is ready. Returns false when the list couldn't be read.
    Task<bool> StreamPipelineViewModelsAsync(Func<PipelineViewModel, int, int, Task> onPipeline);
    Task<List<PipelineViewModel>> GetPipelineViewModelsByRepositoryAsync(string repositoryUrl);
}
