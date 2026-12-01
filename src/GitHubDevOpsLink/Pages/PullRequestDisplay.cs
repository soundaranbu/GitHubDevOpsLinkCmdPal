using System;
using System.Collections.Generic;
using System.Linq;
using GitHubDevOpsLink.Services.Models;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitHubDevOpsLink.Pages;

// Builds the subtitle and status tags shared by the pull request lists.
internal static class PullRequestDisplay
{
    private static readonly OptionalColor White = ColorHelpers.FromRgb(255, 255, 255);
    private static readonly OptionalColor Green = ColorHelpers.FromRgb(26, 127, 55);
    private static readonly OptionalColor Red = ColorHelpers.FromRgb(207, 34, 46);
    private static readonly OptionalColor Amber = ColorHelpers.FromRgb(154, 103, 0);
    private static readonly OptionalColor Gray = ColorHelpers.FromRgb(101, 109, 118);

    // Key changes whenever anything shown changes, so cached list items are rebuilt only when needed
    public sealed record Result(string Subtitle, ITag[] Tags, string Key);

    public static Result Build(GitHubPullRequestEntity pr, string updatedAgo)
    {
        var parts = new List<string> { $"👤 {pr.Author}" };

        var approvers = Split(pr.Approvers);
        if (approvers.Count > 0)
        {
            parts.Add($"✅ {string.Join(", ", approvers)}");
        }

        var changesRequestedBy = Split(pr.ChangesRequestedBy);
        if (changesRequestedBy.Count > 0)
        {
            parts.Add($"❌ {string.Join(", ", changesRequestedBy)}");
        }

        parts.Add($"Updated {updatedAgo}");

        var tags = new List<ITag>();
        AddChecksTag(tags, pr);
        AddMergeTag(tags, pr);

        if (int.TryParse(pr.UnresolvedThreads, out int unresolved) && unresolved > 0)
        {
            tags.Add(CreateTag($"💬 {unresolved} unresolved", Amber, "Review threads that haven't been resolved"));
        }

        string subtitle = string.Join(" | ", parts);
        string key = $"{subtitle}|{string.Join(";", tags.Select(t => t.Text))}";
        return new Result(subtitle, tags.ToArray(), key);
    }

    private static void AddChecksTag(List<ITag> tags, GitHubPullRequestEntity pr)
    {
        string summary = pr.ChecksSummary.Length > 0 ? $" {pr.ChecksSummary}" : string.Empty;
        switch (pr.ChecksStatus)
        {
            case PullRequestChecksStatus.Success:
                tags.Add(CreateTag($"✓ Checks{summary}", Green, "All checks passed"));
                break;
            case PullRequestChecksStatus.Failure:
                tags.Add(CreateTag($"✗ Checks{summary}", Red, "Some checks failed"));
                break;
            case PullRequestChecksStatus.Pending:
                tags.Add(CreateTag($"● Checks{summary}", Amber, "Checks are still running"));
                break;
        }
    }

    private static void AddMergeTag(List<ITag> tags, GitHubPullRequestEntity pr)
    {
        if (pr.IsDraft)
        {
            tags.Add(CreateTag("Draft", Gray, "Draft pull requests can't be merged"));
            return;
        }

        switch (pr.MergeableState)
        {
            case "clean":
            case "has_hooks":
                tags.Add(CreateTag("Mergeable", Green, "No conflicts and all requirements are met"));
                break;
            case "unstable":
                tags.Add(CreateTag("Mergeable (checks failing)", Amber, "No conflicts, but non-required checks are failing"));
                break;
            case "dirty":
                tags.Add(CreateTag("Conflicts", Red, "The branch has merge conflicts"));
                break;
            case "blocked":
                tags.Add(CreateTag("Blocked", Amber, "Merging is blocked, for example by required reviews or checks"));
                break;
            case "behind":
                tags.Add(CreateTag("Behind base", Amber, "The branch is behind the base branch"));
                break;
        }
    }

    // The list item for a pull request. The number is followed by numberSeparator (":" or nothing) in the title.
    public static ListItem CreateItem(StableItemList list, GitHubPullRequestEntity pr, string numberSeparator)
    {
        var display = Build(pr, TimeAgo(pr.UpdatedAt));
        string title = $"{(pr.IsDraft ? "[DRAFT] " : string.Empty)}#{pr.Number}{numberSeparator} {pr.Title}";
        string subtitle = display.Subtitle;

        return list.GetOrCreate(
            $"pr|{pr.HtmlUrl}|{title}|{display.Key}",
            () => new ListItem(new OpenUrlCommand(pr.HtmlUrl))
            {
                Title = title,
                Subtitle = subtitle,
                Tags = display.Tags
            });
    }

    private static string TimeAgo(DateTime dateTime)
    {
        var timeSpan = DateTime.UtcNow - dateTime;

        if (timeSpan.TotalMinutes < 1)
        {
            return "just now";
        }

        if (timeSpan.TotalMinutes < 60)
        {
            return $"{(int)timeSpan.TotalMinutes}m ago";
        }

        if (timeSpan.TotalHours < 24)
        {
            return $"{(int)timeSpan.TotalHours}h ago";
        }

        if (timeSpan.TotalDays < 7)
        {
            return $"{(int)timeSpan.TotalDays}d ago";
        }

        if (timeSpan.TotalDays < 30)
        {
            return $"{(int)(timeSpan.TotalDays / 7)}w ago";
        }

        return timeSpan.TotalDays < 365 ? $"{(int)(timeSpan.TotalDays / 30)}mo ago" : $"{(int)(timeSpan.TotalDays / 365)}y ago";
    }

    private static Tag CreateTag(string text, OptionalColor background, string toolTip) =>
        new(text) { Foreground = White, Background = background, ToolTip = toolTip };

    private static List<string> Split(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
