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
        RecreatePipelinesTableIfKeyChanged(context);
    }

    // Pipelines used to be keyed by id alone, but ids can repeat across projects. The table is only a cache, so it is recreated with the new key.
    private static void RecreatePipelinesTableIfKeyChanged(AppDbContext context)
    {
        var connection = context.Database.GetDbConnection();
        connection.Open();
        try
        {
            using var check = connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('AzureDevOpsPipelines') WHERE pk > 0";
            if (Convert.ToInt32(check.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 3)
            {
                return;
            }

            var statements = new List<string> { "DROP TABLE IF EXISTS AzureDevOpsPipelines" };
            statements.AddRange(context.Database.GenerateCreateScript()
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(statement => statement.Contains("\"AzureDevOpsPipelines\"", StringComparison.Ordinal)));

            foreach (string statement in statements)
            {
                using var command = connection.CreateCommand();
                command.CommandText = statement;
                command.ExecuteNonQuery();
            }
        }
        finally
        {
            connection.Close();
        }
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

    public async Task DeleteAzureDevOpsPipelinesNotFetchedSinceAsync(string organization, IReadOnlyCollection<string> projects, DateTime since)
    {
        await using var context = new AppDbContext();
        var projectNames = projects.ToArray();
        var stale = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == organization && projectNames.Contains(p.Project) && p.LastFetchedAt < since)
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

    public async Task DeleteGitHubPullRequestAsync(long pullRequestId)
    {
        await using var context = new AppDbContext();
        var existing = await context.GitHubPullRequests.FindAsync((int)pullRequestId);
        if (existing != null)
        {
            context.GitHubPullRequests.Remove(existing);
            await context.SaveChangesAsync();
        }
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

    public async Task SaveAzureDevOpsPipelinesAsync(IEnumerable<PipelineViewModel> pipelines, string organization)
    {
        await using var context = new AppDbContext();
        var fetchedAt = DateTime.UtcNow;

        foreach (var pipeline in pipelines)
        {
            var existing = await context.AzureDevOpsPipelines.FindAsync(organization, pipeline.Project, pipeline.Id);
            if (existing != null)
            {
                existing.Name = pipeline.Name;
                existing.Path = pipeline.Path;
                existing.RepositoryUrl = pipeline.RepositoryUrl;
                existing.LastBuildId = pipeline.LastBuildId;
                existing.LastFetchedAt = fetchedAt;
            }
            else
            {
                await context.AzureDevOpsPipelines.AddAsync(new AzureDevOpsPipelineEntity
                {
                    Id = pipeline.Id,
                    Name = pipeline.Name,
                    Path = pipeline.Path,
                    RepositoryUrl = pipeline.RepositoryUrl,
                    Organization = organization,
                    Project = pipeline.Project,
                    LastBuildId = pipeline.LastBuildId,
                    LastFetchedAt = fetchedAt
                });
            }
        }

        await context.SaveChangesAsync();
    }

    public async Task<List<AzureDevOpsPipelineEntity>> GetAzureDevOpsPipelinesAsync(string organization, IReadOnlyCollection<string> projects)
    {
        await using var context = new AppDbContext();
        var projectNames = projects.ToArray();
        return await context.AzureDevOpsPipelines
            .Where(p => p.Organization == organization && projectNames.Contains(p.Project))
            .OrderBy(p => p.Name)
            .ToListAsync();
    }

    public async Task<List<AzureDevOpsPipelineEntity>> GetAzureDevOpsPipelinesByRepositoryAsync(string organization, IReadOnlyCollection<string> projects, string repositoryUrl)
    {
        await using var context = new AppDbContext();
        var projectNames = projects.ToArray();

        string normalizedRepoUrl = NormalizeRepositoryUrl(repositoryUrl);

        var allPipelines = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == organization && projectNames.Contains(p.Project))
            .Where(p => p.RepositoryUrl != null && p.RepositoryUrl != string.Empty)
            .ToListAsync();

        // The normalization can't be translated to SQL
        return allPipelines
            .Where(p => NormalizeRepositoryUrl(p.RepositoryUrl!)
                .Equals(normalizedRepoUrl, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Name)
            .ToList();
    }

    public async Task<DateTime?> GetLastAzureDevOpsPipelineFetchTimeAsync(string organization, IReadOnlyCollection<string> projects)
    {
        await using var context = new AppDbContext();
        var projectNames = projects.ToArray();
        var lastFetch = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == organization && projectNames.Contains(p.Project))
            .OrderByDescending(p => p.LastFetchedAt)
            .Select(p => p.LastFetchedAt)
            .FirstOrDefaultAsync();

        return lastFetch == default ? null : lastFetch;
    }

    public async Task ClearAzureDevOpsPipelinesAsync(string organization, IReadOnlyCollection<string> projects)
    {
        await using var context = new AppDbContext();
        var projectNames = projects.ToArray();
        var pipelines = await context.AzureDevOpsPipelines
            .Where(p => p.Organization == organization && projectNames.Contains(p.Project))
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

        string normalized = url.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? url.Substring(0, url.Length - 4)
            : url;

        normalized = normalized.TrimEnd('/');

        return normalized.ToLowerInvariant();
    }
}
