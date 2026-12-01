using System.Text.Json.Serialization;

namespace GitHubDevOpsLink.Services.Models;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GitHubConfiguration))]
public partial class GitHubJsonContext : JsonSerializerContext
{
}
