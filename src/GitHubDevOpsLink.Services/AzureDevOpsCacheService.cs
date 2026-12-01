using GitHubDevOpsLink.Services.Data;
using GitHubDevOpsLink.Services.Models;

namespace GitHubDevOpsLink.Services;

public sealed class AzureDevOpsCacheService(IDatabaseService databaseService) : IAzureDevOpsCacheService
{
    public async Task SavePipelinesAsync(IEnumerable<PipelineViewModel> pipelines, string organization)
    {
        await databaseService.SaveAzureDevOpsPipelinesAsync(pipelines, organization);
    }

    public async Task RemovePipelinesNotFetchedSinceAsync(string organization, IReadOnlyCollection<string> projects, DateTime since)
    {
        await databaseService.DeleteAzureDevOpsPipelinesNotFetchedSinceAsync(organization, projects, since);
    }

    public async Task<List<AzureDevOpsPipelineEntity>> GetCachedPipelinesAsync(string organization, IReadOnlyCollection<string> projects)
    {
        return await databaseService.GetAzureDevOpsPipelinesAsync(organization, projects);
    }

    public async Task<List<AzureDevOpsPipelineEntity>> GetCachedPipelinesByRepositoryAsync(string organization, IReadOnlyCollection<string> projects, string repositoryUrl)
    {
        return await databaseService.GetAzureDevOpsPipelinesByRepositoryAsync(organization, projects, repositoryUrl);
    }

    public async Task<DateTime?> GetLastFetchTimeAsync(string organization, IReadOnlyCollection<string> projects)
    {
        return await databaseService.GetLastAzureDevOpsPipelineFetchTimeAsync(organization, projects);
    }

    public async Task ClearCacheAsync(string organization, IReadOnlyCollection<string> projects)
    {
        await databaseService.ClearAzureDevOpsPipelinesAsync(organization, projects);
    }

    public PipelineViewModel ConvertToViewModel(AzureDevOpsPipelineEntity entity)
    {
        return new PipelineViewModel
        {
            Id = entity.Id,
            Name = entity.Name,
            Subtitle = $"ID: {entity.Id}",
            Project = entity.Project,
            Path = entity.Path,
            RepositoryUrl = entity.RepositoryUrl,
            LastBuildId = entity.LastBuildId
        };
    }
}
