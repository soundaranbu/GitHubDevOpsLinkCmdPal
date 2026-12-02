using GitHubDevOpsLink.Services.Models;

namespace GitHubDevOpsLink.Services;

public interface IAzureDevOpsCacheService
{
    Task SavePipelinesAsync(IEnumerable<PipelineViewModel> pipelines, string organization);
    Task RemovePipelinesNotFetchedSinceAsync(string organization, IReadOnlyCollection<string> projects, DateTime since);
    Task<List<AzureDevOpsPipelineEntity>> GetCachedPipelinesAsync(string organization, IReadOnlyCollection<string> projects);
    Task<List<AzureDevOpsPipelineEntity>> GetCachedPipelinesByRepositoryAsync(string organization, IReadOnlyCollection<string> projects, string repositoryUrl);
    Task<DateTime?> GetLastFetchTimeAsync(string organization, IReadOnlyCollection<string> projects);
    Task ClearCacheAsync(string organization, IReadOnlyCollection<string> projects);
    PipelineViewModel ConvertToViewModel(AzureDevOpsPipelineEntity entity);
}
