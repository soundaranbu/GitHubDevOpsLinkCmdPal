using System.Text.Json.Serialization;

namespace GitHubDevOpsLink.Services.Models;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AzureDevOpsConfiguration))]
public partial class AzureDevOpsJsonContext : JsonSerializerContext
{
}
