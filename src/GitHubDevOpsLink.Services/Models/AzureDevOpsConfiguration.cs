using System.Text.Json.Serialization;

namespace GitHubDevOpsLink.Services.Models;

public sealed class AzureDevOpsConfiguration
{
    public string? Organization { get; set; }

    // One or more project names, comma separated
    public string? Project { get; set; }

    [JsonIgnore]
    public string[] ProjectNames => ParseProjects(Project);

    public string? Token { get; set; }

    public string[]? Paths { get; set; }

    public static string[] ParseProjects(string? projects) =>
        (projects ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
