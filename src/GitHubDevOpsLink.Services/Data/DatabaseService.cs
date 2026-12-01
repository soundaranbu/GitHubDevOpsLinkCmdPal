using GitHubDevOpsLink.Services.Models;
using Microsoft.EntityFrameworkCore;
using Octokit;

namespace GitHubDevOpsLink.Services.Data;

public sealed class DatabaseService : IDatabaseService
{
    public DatabaseService()
    {
        using var context = new AppDbContext();
        context.Database.EnsureCreated();
        AddPullRequestColumnsIfMissing(context, "Topics", "Assignees", "RequestedReviewers", "Approvers", "ChangesRequestedBy", "ChecksStatus", "ChecksSummary", "MergeableState", "UnresolvedThreads");
    }

    // EnsureCreated never alters an existing database, so databases created before these columns existed are upgraded here
    private static void AddPullRequestColumnsIfMissing(AppDbContext context, params string[] columns)
    {
        var connection = context.Database.GetDbConnection();
        connection.Open();
        try
        {
            bool added = false;
            foreach (string column in columns)
            {
                using var check = connection.CreateCommand();
                check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('GitHubPullRequests') WHERE name = '{column}'";
                if (Convert.ToInt32(check.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
                {
                    continue;
                }

                using var alter = connection.CreateCommand();
                alter.CommandText = $"ALTER TABLE GitHubPullRequests ADD COLUMN {column} TEXT NOT NULL DEFAULT ''";
                alter.ExecuteNonQuery();
                added = true;
            }

            if (added)
            {
                // Cached rows lack the new data, so drop them to force a fresh fetch
                using var clear = connection.CreateCommand();
                clear.CommandText = "DELETE FROM GitHubPullRequests";
                clear.ExecuteNonQuery();
            }
        }
        finally
        {
            connection.Close();
        }
    }

    public async Task SaveGitHubRepositoriesAsync(IEnumerable<Repository> repositories, string owner)
    {
        await using var context = new AppDbContext();

        var entities = repositories.Select(repo => new GitHubRepositoryEntity
        {
            Id = repo.Id,
            Name = repo.Name,
            FullName = repo.FullName,
            Description = repo.Description,
            HtmlUrl = repo.HtmlUrl,
            Private = repo.Private,
            StargazersCount = repo.StargazersCount,
            Language = repo.Language,
            Owner = owner,
            CreatedAt = repo.CreatedAt.UtcDateTime,
            UpdatedAt = repo.UpdatedAt.UtcDateTime,
            LastFetchedAt = DateTime.UtcNow
        }).ToList();

        foreach (var entity in entities)
        {
            var existing = await context.GitHubRepositories.FindAsync(entity.Id);
            if (existing != null)
            {
                // Update existing
                existing.Name = entity.Name;
                existing.FullName = entity.FullName;
                existing.Description = entity.Description;
                existing.HtmlUrl = entity.HtmlUrl;
                existing.Private = entity.Private;
                existing.StargazersCount = entity.StargazersCount;
                existing.Language = entity.Language;
                existing.Owner = entity.Owner;
                existing.UpdatedAt = entity.UpdatedAt;
                existing.LastFetchedAt = entity.LastFetchedAt;
            }
            else
            {
                // Add new
                await context.GitHubRepositories.AddAsync(entity);
            }
        }

        await context.SaveChangesAsync();
    }

    public async Task DeleteGitHubRepositoriesNotFetchedSinceAsync(string owner, DateTime since)
    {
        await using var context = new AppDbContext();
        var stale = await context.GitHubRepositories
            .Where(r => r.Owner == owner && r.LastFetchedAt < since)
            .ToListAsync();

        if (stale.Count > 0)
        {
            context.GitHubRepositories.RemoveRange(stale);
            await context.SaveChangesAsync();
        }
    }

    public async Task DeleteAzureDevOpsPipelinesNotFetchedSinceAsync(string organization, string project, DateTime since)
    {
        await using var context = new AppDbContext();
        var stale = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == organization && p.Project == project && p.LastFetchedAt < since)
            .ToListAsync();

        if (stale.Count > 0)
        {
            context.AzureDevOpsPipelines.RemoveRange(stale);
            await context.SaveChangesAsync();
        }
    }

    public async Task<List<GitHubRepositoryEntity>> GetGitHubRepositoriesAsync(string owner)
    {
        await using var context = new AppDbContext();
        var ownerParam = owner;
        return await context.GitHubRepositories
            .Where(r => r.Owner == ownerParam)
            .OrderBy(r => r.FullName)
            .ToListAsync();
    }

    public async Task<List<GitHubRepositoryEntity>> GetAllGitHubRepositoriesAsync()
    {
        await using var context = new AppDbContext();
        return await context.GitHubRepositories
            .OrderBy(r => r.FullName)
            .ToListAsync();
    }

    public async Task<DateTime?> GetLastGitHubRepositoryFetchTimeAsync(string owner)
    {
        await using var context = new AppDbContext();
        var ownerParam = owner;
        var lastFetch = await context.GitHubRepositories
            .Where(r => r.Owner == ownerParam)
            .OrderByDescending(r => r.LastFetchedAt)
            .Select(r => r.LastFetchedAt)
            .FirstOrDefaultAsync();

        return lastFetch == default ? null : lastFetch;
    }

    public async Task ClearGitHubRepositoriesAsync(string owner)
    {
        await using var context = new AppDbContext();
        var ownerParam = owner;
        var repos = await context.GitHubRepositories
            .Where(r => r.Owner == ownerParam)
            .ToListAsync();

        context.GitHubRepositories.RemoveRange(repos);
        await context.SaveChangesAsync();
    }

    public async Task ClearAllAsync()
    {
        await using var context = new AppDbContext();
        context.GitHubPullRequests.RemoveRange(await context.GitHubPullRequests.ToListAsync());
        context.GitHubRepositories.RemoveRange(await context.GitHubRepositories.ToListAsync());
        context.AzureDevOpsPipelines.RemoveRange(await context.AzureDevOpsPipelines.ToListAsync());
        await context.SaveChangesAsync();
    }

    public async Task UpdateRepositoryLocalPathAsync(long repositoryId, string? localPath)
    {
        await using var context = new AppDbContext();
        var repository = await context.GitHubRepositories.FindAsync(repositoryId);
        if (repository != null)
        {
            repository.LocalPath = localPath;
            await context.SaveChangesAsync();
        }
    }

    public async Task<string?> GetRepositoryLocalPathAsync(long repositoryId)
    {
        await using var context = new AppDbContext();
        var repository = await context.GitHubRepositories.FindAsync(repositoryId);
        return repository?.LocalPath;
    }

    public async Task DeleteGitHubPullRequestsNotFetchedSinceAsync(string owner, DateTime since)
    {
        await using var context = new AppDbContext();
        var stale = await context.GitHubPullRequests
            .Where(pr => pr.Owner == owner && pr.LastFetchedAt < since)
            .ToListAsync();

        if (stale.Count > 0)
        {
            context.GitHubPullRequests.RemoveRange(stale);
            await context.SaveChangesAsync();
        }
    }

    // resetDetails clears the review, check and merge data of rows that already exist so it is loaded again
    public async Task SaveGitHubPullRequestsAsync(IEnumerable<PullRequest> pullRequests, string owner, bool resetDetails = false)
    {
        await using var context = new AppDbContext();

        var entities = pullRequests.Select(pr => new GitHubPullRequestEntity
        {
            Id = (int)pr.Id,
            Number = pr.Number,
            Title = pr.Title,
            HtmlUrl = pr.HtmlUrl,
            State = pr.State.StringValue,
            RepositoryName = pr.Base.Repository.Name,
            RepositoryFullName = pr.Base.Repository.FullName,
            Author = pr.User.Login,
            CreatedAt = pr.CreatedAt.UtcDateTime,
            UpdatedAt = pr.UpdatedAt.UtcDateTime,
            IsDraft = pr.Draft,
            Owner = owner,
            Topics = string.Join(',', pr.Base.Repository.Topics ?? []),
            Assignees = string.Join(',', (pr.Assignees ?? []).Select(u => u.Login)),
            RequestedReviewers = string.Join(',', (pr.RequestedReviewers ?? []).Select(u => u.Login)),
            LastFetchedAt = DateTime.UtcNow
        }).ToList();

        foreach (var entity in entities)
        {
            var existing = await context.GitHubPullRequests.FindAsync(entity.Id);
            if (existing != null)
            {
                // Update existing
                existing.Number = entity.Number;
                existing.Title = entity.Title;
                existing.HtmlUrl = entity.HtmlUrl;
                existing.State = entity.State;
                existing.RepositoryName = entity.RepositoryName;
                existing.RepositoryFullName = entity.RepositoryFullName;
                existing.Author = entity.Author;
                existing.UpdatedAt = entity.UpdatedAt;
                existing.IsDraft = entity.IsDraft;
                existing.Topics = entity.Topics;
                existing.Assignees = entity.Assignees;
                existing.RequestedReviewers = entity.RequestedReviewers;
                existing.Owner = entity.Owner;
                existing.LastFetchedAt = entity.LastFetchedAt;

                if (resetDetails)
                {
                    existing.Approvers = string.Empty;
                    existing.ChangesRequestedBy = string.Empty;
                    existing.ChecksStatus = string.Empty;
                    existing.ChecksSummary = string.Empty;
                    existing.MergeableState = string.Empty;
                    existing.UnresolvedThreads = string.Empty;
                }
            }
            else
            {
                // Add new
                await context.GitHubPullRequests.AddAsync(entity);
            }
        }

        await context.SaveChangesAsync();
    }

    public async Task UpdateGitHubPullRequestDetailsAsync(IReadOnlyDictionary<long, PullRequestDetails> details)
    {
        await using var context = new AppDbContext();

        foreach (var (id, detail) in details)
        {
            var existing = await context.GitHubPullRequests.FindAsync((int)id);
            if (existing == null)
            {
                continue;
            }

            existing.Approvers = string.Join(',', detail.Approvers);
            existing.ChangesRequestedBy = string.Join(',', detail.ChangesRequestedBy);
            existing.ChecksStatus = detail.ChecksStatus;
            existing.ChecksSummary = detail.ChecksSummary;
            existing.MergeableState = detail.MergeableState;
            existing.UnresolvedThreads = detail.UnresolvedThreads?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        }

        await context.SaveChangesAsync();
    }

    public async Task<List<GitHubPullRequestEntity>> GetGitHubPullRequestsAsync(string owner)
    {
        await using var context = new AppDbContext();
        var ownerParam = owner;
        return await context.GitHubPullRequests
            .Where(pr => pr.Owner == ownerParam)
            .OrderByDescending(pr => pr.UpdatedAt)
            .ToListAsync();
    }

    public async Task<DateTime?> GetLastGitHubPullRequestFetchTimeAsync(string owner)
    {
        await using var context = new AppDbContext();
        var ownerParam = owner;
        var lastFetch = await context.GitHubPullRequests
            .Where(pr => pr.Owner == ownerParam)
            .OrderByDescending(pr => pr.LastFetchedAt)
            .Select(pr => pr.LastFetchedAt)
            .FirstOrDefaultAsync();

        return lastFetch == default ? null : lastFetch;
    }

    public async Task ClearGitHubPullRequestsAsync(string owner)
    {
        await using var context = new AppDbContext();
        var ownerParam = owner;
        var pullRequests = await context.GitHubPullRequests
            .Where(pr => pr.Owner == ownerParam)
            .ToListAsync();

        context.GitHubPullRequests.RemoveRange(pullRequests);
        await context.SaveChangesAsync();
    }

    public async Task SaveAzureDevOpsPipelinesAsync(IEnumerable<PipelineViewModel> pipelines, string organization, string project)
    {
        await using var context = new AppDbContext();

        var entities = pipelines.Select(pipeline => new AzureDevOpsPipelineEntity
        {
            Id = pipeline.Id,
            Name = pipeline.Name,
            Path = pipeline.Path,
            RepositoryUrl = pipeline.RepositoryUrl,
            Organization = organization,
            Project = project,
            LastBuildId = pipeline.LastBuildId,
            LastFetchedAt = DateTime.UtcNow
        }).ToList();

        foreach (var entity in entities)
        {
            var existing = await context.AzureDevOpsPipelines.FindAsync(entity.Id);
            if (existing != null)
            {
                // Update existing
                existing.Name = entity.Name;
                existing.Path = entity.Path;
                existing.RepositoryUrl = entity.RepositoryUrl;
                existing.Organization = entity.Organization;
                existing.Project = entity.Project;
                existing.LastBuildId = entity.LastBuildId;
                existing.LastFetchedAt = entity.LastFetchedAt;
            }
            else
            {
                // Add new
                await context.AzureDevOpsPipelines.AddAsync(entity);
            }
        }

        await context.SaveChangesAsync();
    }

    public async Task<List<AzureDevOpsPipelineEntity>> GetAzureDevOpsPipelinesAsync(string organization, string project)
    {
        await using var context = new AppDbContext();
        var orgParam = organization;
        var projParam = project;
        return await context.AzureDevOpsPipelines
            .Where(p => p.Organization == orgParam && p.Project == projParam)
            .OrderBy(p => p.Name)
            .ToListAsync();
    }

    public async Task<List<AzureDevOpsPipelineEntity>> GetAzureDevOpsPipelinesByRepositoryAsync(string repositoryUrl)
    {
        await using var context = new AppDbContext();
        
        // Normalize the repository URL for comparison
        string normalizedRepoUrl = NormalizeRepositoryUrl(repositoryUrl);

        // First get all pipelines from database
        var allPipelines = await context.AzureDevOpsPipelines
            .Where(p => p.RepositoryUrl != null && p.RepositoryUrl != string.Empty)
            .ToListAsync();

        // Then filter on client-side with normalized URLs
        return allPipelines
            .Where(p => NormalizeRepositoryUrl(p.RepositoryUrl!)
                .Equals(normalizedRepoUrl, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Name)
            .ToList();
    }

    public async Task<DateTime?> GetLastAzureDevOpsPipelineFetchTimeAsync(string organization, string project)
    {
        await using var context = new AppDbContext();
        var orgParam = organization;
        var projParam = project;
        var lastFetch = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == orgParam && p.Project == projParam)
            .OrderByDescending(p => p.LastFetchedAt)
            .Select(p => p.LastFetchedAt)
            .FirstOrDefaultAsync();

        return lastFetch == default ? null : lastFetch;
    }

    public async Task ClearAzureDevOpsPipelinesAsync(string organization, string project)
    {
        await using var context = new AppDbContext();
        var orgParam = organization;
        var projParam = project;
        var pipelines = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == orgParam && p.Project == projParam)
            .ToListAsync();

        context.AzureDevOpsPipelines.RemoveRange(pipelines);
        await context.SaveChangesAsync();
    }

    private static string NormalizeRepositoryUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return string.Empty;
        }

        // Remove trailing .git suffix
        string normalized = url.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? url.Substring(0, url.Length - 4)
            : url;

        // Remove trailing slashes
        normalized = normalized.TrimEnd('/');

        // Convert to lowercase for case-insensitive comparison
        return normalized.ToLowerInvariant();
    }
}
