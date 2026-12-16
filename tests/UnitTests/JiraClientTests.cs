// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Integrations;
using Aftory.Infrastructure.Integrations;

namespace Aftory.UnitTests;

/// <summary>PSCP-063: what the Jira adapter reads from Jira answers, and the one flag it derives from them.</summary>
public class JiraClientTests
{
    [Theory]
    [InlineData("2026-12-16T10:00:00.000+0100", "2026-12-16T09:00:00Z")]
    [InlineData("2026-12-16T10:00:00.000+0000", "2026-12-16T10:00:00Z")]
    [InlineData("2026-12-16T10:00:00.000-0530", "2026-12-16T15:30:00Z")]
    [InlineData("2026-12-16T10:00:00.000Z", "2026-12-16T10:00:00Z")]
    [InlineData("2026-12-16T10:00:00+01:00", "2026-12-16T09:00:00Z")]
    public void Jira_times_are_read_with_their_offset(string value, string utc) =>
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), JiraClient.Time(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yesterday")]
    public void A_missing_or_unreadable_time_is_no_time(string? value) => Assert.Null(JiraClient.Time(value));

    [Theory]
    [InlineData("new", JiraStatusCategory.ToDo)]
    [InlineData("indeterminate", JiraStatusCategory.InProgress)]
    [InlineData("done", JiraStatusCategory.Done)]
    [InlineData("undefined", JiraStatusCategory.Unknown)]
    [InlineData(null, JiraStatusCategory.Unknown)]
    public void Status_categories_map_by_their_fixed_key_not_by_the_status_name(string? key, JiraStatusCategory expected) =>
        Assert.Equal(expected, JiraClient.Category(key));

    [Theory]
    [InlineData("SEC-1", true)]
    [InlineData("OPS_2-1234", true)]
    [InlineData("SEC-0", false)]
    [InlineData("sec-1", false)]
    [InlineData("SEC-", false)]
    [InlineData("1SEC-1", false)]
    [InlineData("SEC-1/../../admin", false)]
    public void Issue_keys_are_checked_before_they_reach_a_URL(string key, bool valid) => Assert.Equal(valid, JiraClient.IssueKey().IsMatch(key));

    [Theory]
    [InlineData(CampaignTaskStatus.Open, true)]
    [InlineData(CampaignTaskStatus.InProgress, true)]
    [InlineData(CampaignTaskStatus.Done, false)]
    [InlineData(CampaignTaskStatus.Cancelled, false)]
    public void A_done_ticket_is_flagged_only_while_the_task_is_still_open(CampaignTaskStatus task, bool flagged)
    {
        var link = new JiraLink { IssueKey = "SEC-1", IssueId = "10001", StatusCategory = JiraStatusCategory.Done };
        Assert.Equal(flagged, new JiraLinkView(link, "https://jira.example/browse/SEC-1", task).JiraDoneTaskOpen);
        link.StatusCategory = JiraStatusCategory.InProgress;
        Assert.False(new JiraLinkView(link, "https://jira.example/browse/SEC-1", task).JiraDoneTaskOpen);
    }

    [Theory]
    [InlineData("https://jira.example:443", "https://jira.example")]
    [InlineData("https://jira.example:8443/jira", "https://jira.example:8443/jira")]
    [InlineData("http://jira.example:80/jira", "http://jira.example/jira")]
    public void Browse_links_leave_out_the_default_port(string stored, string shown) => Assert.Equal(shown, JiraService.Browsable(stored));
}
