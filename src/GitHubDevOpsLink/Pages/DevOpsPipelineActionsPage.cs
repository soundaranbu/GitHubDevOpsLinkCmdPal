using System.Collections.Generic;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink.Pages;

internal sealed partial class DevOpsPipelineActionsPage : ListPage
{
    private readonly PipelineViewModel _pipeline;
    private readonly string _organization;

    public DevOpsPipelineActionsPage(
        PipelineViewModel pipeline,
        string organization)
    {
        _pipeline = pipeline;
        _organization = organization;

        Icon = IconHelpers.FromRelativePath("Assets\\StoreLogo.png");
        Title = pipeline.Name;
        Name = "Pipeline Actions";
    }

    public override IListItem[] GetItems()
    {
        var items = new List<IListItem>();

        string pipelineUrl = $"https://dev.azure.com/{Uri.EscapeDataString(_organization)}/{Uri.EscapeDataString(_pipeline.Project)}/_build?definitionId={_pipeline.Id}";

        items.Add(
            new ListItem(new OpenUrlCommand(pipelineUrl))
            {
                Title = "Open Pipeline",
                Subtitle = "View pipeline definition in Azure DevOps"
            });

        if (!string.IsNullOrEmpty(_pipeline.RepositoryUrl))
        {
            items.Add(
                new ListItem(new OpenUrlCommand(_pipeline.RepositoryUrl))
                {
                    Title = "Open Repository",
                    Subtitle = "View source code repository"
                });
        }

        if (_pipeline.LastBuildId.HasValue)
        {
            string lastRunUrl = $"https://dev.azure.com/{Uri.EscapeDataString(_organization)}/{Uri.EscapeDataString(_pipeline.Project)}/_build/results?buildId={_pipeline.LastBuildId.Value}";
            items.Add(
                new ListItem(new OpenUrlCommand(lastRunUrl))
                {
                    Title = "▶️ Open Last Run",
                    Subtitle = $"View latest build results (Build ID: {_pipeline.LastBuildId.Value})"
                });
        }

        items.Add(
            new ListItem(new NoOpCommand())
            {
                Title = "Pipeline Information",
                Subtitle = _pipeline.Subtitle
            });

        if (!string.IsNullOrEmpty(_pipeline.Path))
        {
            items.Add(
                new ListItem(new NoOpCommand())
                {
                    Title = "Path",
                    Subtitle = _pipeline.Path
                });
        }

        return items.ToArray();
    }
}
