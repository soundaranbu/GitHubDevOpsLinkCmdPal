using GitHubDevOpsLink.Services;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class GitHubTokenConfigPage : ContentPage
{
    private const string Instructions = """
        To access your GitHub repositories, you need to provide a Personal Access Token and optional filtering configuration.

        **Steps to create a token:**

        1. Go to GitHub Settings → Developer settings → Personal access tokens → Tokens (classic)
        2. Click 'Generate new token (classic)'
        3. Select scopes: **repo** (Full control of private repositories) and **read:org** (Read organization membership)
        4. Generate token and copy it

        Work Folder Path is where your GitHub repositories are cloned locally. This enables opening repos in VS Code or Visual Studio.

        Your configuration is stored in your local application data folder. The access token is encrypted so that only your Windows account can read it.
        """;

    private readonly GitHubTokenConfigForm _form = new();

    public GitHubTokenConfigPage()
    {
        Name = "Configure";
        Title = "GitHub Configuration";
        Icon = IconHelpers.FromRelativePath("Assets\\StoreLogo.png");
    }

    public override IContent[] GetContent() => [new MarkdownContent(Instructions), _form];
}

internal sealed partial class GitHubTokenConfigForm : FormContent
{
    private const string TokenKey = "Token";
    private const string OrganizationKey = "Organization";
    private const string TeamNamesKey = "TeamNames";
    private const string TopicsKey = "Topics";
    private const string ReviewTopicsKey = "ReviewTopics";
    private const string WorkFolderPathKey = "WorkFolderPath";
    private const string RefreshIntervalKey = "RefreshIntervalMinutes";

    private const string ActionKey = "action";
    private const string SaveAction = "save";
    private const string ValidateAction = "validate";

    private readonly ILogger<GitHubTokenConfigForm> _logger;
    private readonly IGitHubService _gitHubService;

    private readonly Setting<string> _token;
    private readonly Setting<string> _organization;
    private readonly Setting<string> _teamNames;
    private readonly Setting<string> _topics;
    private readonly Setting<string> _reviewTopics;
    private readonly Setting<string> _workFolderPath;
    private readonly Setting<string> _refreshInterval;
    private readonly List<Setting<string>> _fields;

    private string? _statusMessage;
    private bool _statusIsError;

    public GitHubTokenConfigForm()
    {
        _logger = ServiceContainer.GetService<ILoggerFactory>().CreateLogger<GitHubTokenConfigForm>();
        _gitHubService = ServiceContainer.GetService<IGitHubService>();

        var existingConfig = _gitHubService.Configuration;

        _logger.LogInformation("Loaded existing configuration - Organization: {Organization}, Teams: {TeamCount}, Topics: {TopicCount}, WorkFolder: {WorkFolder}",
            string.IsNullOrEmpty(existingConfig?.Organization) ? "(not set)" : existingConfig.Organization,
            existingConfig?.TeamNames?.Length ?? 0,
            existingConfig?.Topics?.Length ?? 0,
            string.IsNullOrEmpty(existingConfig?.WorkFolderPath) ? "(not set)" : existingConfig.WorkFolderPath);

        _token = new SecretTextSetting(
            TokenKey,
            "Token",
            "GitHub Personal Access Token",
            existingConfig?.Token ?? string.Empty)
        {
            IsRequired = true,
            ErrorMessage = "Token is required",
            Placeholder = "******",
        };

        _organization = new TextSetting(
            OrganizationKey,
            "Organization",
            "Organization (optional)",
            existingConfig?.Organization ?? string.Empty)
        {
            Placeholder = "your-organization",
        };

        _teamNames = new TextSetting(
            TeamNamesKey,
            "Team Names",
            "Team Names (comma-separated, optional)",
            existingConfig?.TeamNames != null ? string.Join(",", existingConfig.TeamNames) : string.Empty)
        {
            Placeholder = "team1,team2,team3",
        };

        _topics = new TextSetting(
            TopicsKey,
            "Topics",
            "Topics (comma-separated, optional)",
            existingConfig?.Topics != null ? string.Join(",", existingConfig.Topics) : string.Empty)
        {
            Placeholder = "topic1,topic2,topic3",
        };

        _reviewTopics = new TextSetting(
            ReviewTopicsKey,
            "Review Topics",
            "Review Topics (comma-separated, optional). Open PRs from others in repos with these topics are added to \"PRs to review\"",
            existingConfig?.ReviewTopics != null ? string.Join(",", existingConfig.ReviewTopics) : string.Empty)
        {
            Placeholder = "topic1,topic2",
        };

        _workFolderPath = new FolderPathSetting(
            WorkFolderPathKey,
            "Work Folder Path",
            "Work Folder Path (optional)",
            existingConfig?.WorkFolderPath ?? string.Empty)
        {
            Placeholder = "C:\\Work\\Projects",
        };

        _refreshInterval = new TextSetting(
            RefreshIntervalKey,
            "Refresh Interval",
            $"Refresh pull requests every N minutes (minimum {GitHubConfiguration.MinimumRefreshIntervalMinutes}, 0 to turn off, also stopping live updates from notifications, empty for {GitHubConfiguration.DefaultRefreshIntervalMinutes})",
            existingConfig?.RefreshIntervalMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)
        {
            Placeholder = GitHubConfiguration.DefaultRefreshIntervalMinutes.ToString(CultureInfo.InvariantCulture),
        };

        _fields = [_token, _organization, _teamNames, _topics, _reviewTopics, _workFolderPath, _refreshInterval];

        RenderTemplate();
    }

    public override ICommandResult SubmitForm(string payload) => HandleSubmit(payload, payload);

    public override ICommandResult SubmitForm(string inputs, string data) => HandleSubmit(inputs, data);

    private CommandResult HandleSubmit(string inputs, string data)
    {
        _logger.LogInformation("GitHubTokenConfigForm.SubmitForm() - Form submission started");

        try
        {
            var formInput = JsonNode.Parse(inputs)?.AsObject();
            if (formInput == null)
            {
                _logger.LogError("Failed to parse form data");
                new ToastStatusMessage("Failed to parse form data").Show();
                return CommandResult.KeepOpen();
            }

            foreach (var field in _fields)
            {
                field.Update(formInput);
            }

            string? action = TryParseObject(data)?[ActionKey]?.ToString() ?? formInput[ActionKey]?.ToString();

            return action == ValidateAction ? Validate() : Save();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing GitHub configuration form");
            new ToastStatusMessage($"Error: {ex.Message}").Show();
            return CommandResult.KeepOpen();
        }
    }

    private CommandResult Validate()
    {
        string? token = _token.Value?.Trim();
        string? organization = _organization.Value?.Trim();

        if (string.IsNullOrWhiteSpace(token))
        {
            return ShowStatus(false, "Token cannot be empty");
        }

        _logger.LogInformation("Validating GitHub connection - Organization: {Organization}",
            string.IsNullOrWhiteSpace(organization) ? "(not set)" : organization);

        var result = _gitHubService.ValidateConnectionAsync(token, organization)
                                   .GetAwaiter()
                                   .GetResult();

        if (result.IsSuccess)
        {
            _logger.LogInformation("GitHub connection validated: {Message}", result.Message);
        }
        else
        {
            _logger.LogWarning("GitHub connection validation failed: {Message}", result.Message);
        }

        return ShowStatus(result.IsSuccess, result.Message);
    }

    private CommandResult Save()
    {
        string? token = _token.Value?.Trim();
        string? organization = _organization.Value?.Trim();
        string? teamNamesInput = _teamNames.Value?.Trim();
        string? topicsInput = _topics.Value?.Trim();
        string? reviewTopicsInput = _reviewTopics.Value?.Trim();
        string? workFolderPath = _workFolderPath.Value?.Trim();

        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Validation failed: Token is empty");
            return ShowStatus(false, "Token cannot be empty");
        }

        int? refreshIntervalMinutes = null;
        string? refreshIntervalInput = _refreshInterval.Value?.Trim();
        if (!string.IsNullOrEmpty(refreshIntervalInput))
        {
            if (!int.TryParse(refreshIntervalInput, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                || (minutes != 0 && minutes < GitHubConfiguration.MinimumRefreshIntervalMinutes))
            {
                return ShowStatus(false, $"Refresh interval must be 0 or at least {GitHubConfiguration.MinimumRefreshIntervalMinutes} minutes");
            }

            refreshIntervalMinutes = minutes;
        }

        string[]? teamNames = null;
        if (!string.IsNullOrWhiteSpace(teamNamesInput))
        {
            teamNames = teamNamesInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _logger.LogDebug("Parsed {TeamCount} team names from input", teamNames.Length);
        }

        string[]? topics = null;
        if (!string.IsNullOrWhiteSpace(topicsInput))
        {
            topics = topicsInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _logger.LogDebug("Parsed {TopicCount} topics from input", topics.Length);
        }

        string[]? reviewTopics = null;
        if (!string.IsNullOrWhiteSpace(reviewTopicsInput))
        {
            reviewTopics = reviewTopicsInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _logger.LogDebug("Parsed {TopicCount} review topics from input", reviewTopics.Length);
        }

        _logger.LogInformation("Saving GitHub configuration - Organization: {Organization}, Teams: {TeamCount}, Topics: {TopicCount}, WorkFolder: {WorkFolder}",
            string.IsNullOrWhiteSpace(organization) ? "(not set)" : organization,
            teamNames?.Length ?? 0,
            topics?.Length ?? 0,
            string.IsNullOrWhiteSpace(workFolderPath) ? "(not set)" : workFolderPath);

        _gitHubService.SaveConfig(token, organization, teamNames, topics, reviewTopics, workFolderPath, refreshIntervalMinutes);

        _logger.LogInformation("GitHub configuration saved successfully");
        new ToastStatusMessage("GitHub configuration saved successfully!").Show();

        _statusMessage = null;
        RenderTemplate();
        return CommandResult.GoHome();
    }

    // Re-renders the card with the values just submitted plus the result message, and keeps the page open.
    private CommandResult ShowStatus(bool success, string message)
    {
        _statusMessage = message;
        _statusIsError = !success;
        RenderTemplate();

        new ToastStatusMessage(message).Show();
        return CommandResult.KeepOpen();
    }

    private void RenderTemplate()
    {
        var body = new JsonArray();
        foreach (var field in _fields)
        {
            body.Add(ToNode(field.ToDictionary()));
        }

        if (!string.IsNullOrEmpty(_statusMessage))
        {
            // Typed as JsonNode so the non-generic Add is used (the generic one is not trim or AOT safe)
            JsonNode status = new JsonObject
            {
                ["type"] = "TextBlock",
                ["text"] = _statusMessage,
                ["wrap"] = true,
                ["weight"] = "bolder",
                ["color"] = _statusIsError ? "attention" : "good",
                ["spacing"] = "medium",
            };
            body.Add(status);
        }

        var card = new JsonObject
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.5",
            ["body"] = body,
            ["actions"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "Action.Submit",
                    ["title"] = "Save",
                    ["style"] = "positive",
                    ["data"] = new JsonObject { [ActionKey] = SaveAction },
                },
                new JsonObject
                {
                    ["type"] = "Action.Submit",
                    ["title"] = "Validate Connection",
                    ["data"] = new JsonObject { [ActionKey] = ValidateAction },
                }),
        };

        TemplateJson = card.ToJsonString();
    }

    private static JsonNode? ToNode(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case string s:
                return JsonValue.Create(s);
            case bool b:
                return JsonValue.Create(b);
            case Dictionary<string, object> dictionary:
                var obj = new JsonObject();
                foreach (var pair in dictionary)
                {
                    obj[pair.Key] = ToNode(pair.Value);
                }

                return obj;
            default:
                return JsonValue.Create(value.ToString());
        }
    }

    private static JsonObject? TryParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    // TextSetting has no password option, so the token input style is added to the card element.
    private sealed class SecretTextSetting : TextSetting
    {
        public SecretTextSetting(string key, string label, string description, string defaultValue)
            : base(key, label, description, defaultValue)
        {
        }

        public override Dictionary<string, object> ToDictionary()
        {
            var card = base.ToDictionary();
            card["style"] = "password";
            return card;
        }
    }

    // Local equivalent of the toolkit's FilePathSetting (folder mode), which is not in the published package yet.
    // Hosts that don't know the element render the Input.Text fallback and still round-trip the value.
    private sealed class FolderPathSetting : Setting<string>
    {
        public string Placeholder { get; set; } = string.Empty;

        public FolderPathSetting(string key, string label, string description, string defaultValue)
            : base(key, label, description, defaultValue)
        {
        }

        public override Dictionary<string, object> ToDictionary()
        {
            return new Dictionary<string, object>
            {
                { "type", "Input.CommandPalette.FilePath" },
                { "id", Key },
                { "label", string.Empty },
                { "header", Label },
                { "description", Description },
                { "value", Value ?? string.Empty },
                { "isRequired", IsRequired },
                { "errorMessage", ErrorMessage },
                { "selectionMode", "folder" },
                { "placeholder", Placeholder },
                {
                    "fallback", new Dictionary<string, object>
                    {
                        { "type", "Input.Text" },
                        { "id", Key },
                        { "title", Label },
                        { "label", Description },
                        { "value", Value ?? string.Empty },
                        { "isRequired", IsRequired },
                        { "errorMessage", ErrorMessage },
                        { "placeholder", Placeholder },
                    }
                },
            };
        }

        public override void Update(JsonObject payload)
        {
            if (payload[Key] is JsonValue value && value.TryGetValue<string>(out var submitted))
            {
                Value = submitted;
            }
        }

        public override string ToState() => $"\"{Key}\": {JsonValue.Create(Value ?? string.Empty)!.ToJsonString()}";
    }
}
