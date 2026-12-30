// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-059: row-level security admits every tenant only inside an explicit cross-tenant section. Each section is
/// listed here and in docs/17 §2 with its reason, so a new one fails this test until it is reviewed and added to both.
/// </summary>
public class CrossTenantInventoryTests
{
    private static readonly Regex Section = new(@"\.CrossTenant\(\)|CreateCrossTenantScope\(\)", RegexOptions.Compiled);

    /// <summary>File (under src) and how many sections it opens: docs/17 §2 gives the reason for each.</summary>
    private static readonly Dictionary<string, int> Reviewed = new(StringComparer.Ordinal)
    {
        ["Api/Commands/VerifyCommand.cs"] = 1,                       // operator check: counts and document hashes of all tenants
        ["Infrastructure/Advisories/AdvisoryCorrelation.cs"] = 1,    // scheduler: which tenants have new SBOM revisions or advisories to correlate
        ["Infrastructure/Advisories/AdvisoryVendorSync.cs"] = 1,    // KEV refresh: which tenants have no catalogue or an older one
        ["Infrastructure/Ai/AiTaskRunner.cs"] = 3,                   // AI queue: claiming a task, ending abandoned ones, deleting expired ones
        ["Infrastructure/Alerts/AlertDeadlines.cs"] = 1,             // sweep: which tenants set response times for alerts
        ["Infrastructure/Campaigns/CampaignClosure.cs"] = 1,         // sweep: which tenants have closed campaigns
        ["Infrastructure/CustomerAccess/CustomerPortalSync.cs"] = 1, // worker: which customer links need the portal
        ["Infrastructure/Evidence/FleetEvaluator.cs"] = 1,           // sweep: which tenants have installations
        ["Infrastructure/Evidence/FleetReports.cs"] = 1,             // scheduler: which report schedules are due
        ["Infrastructure/Evidence/Retention.cs"] = 1,                // sweep: which tenants have node evaluations
        ["Infrastructure/Evidence/SourceAccess.cs"] = 1,             // integration token lookup, before the tenant is known
        ["Infrastructure/Identity/ApiTokenService.cs"] = 1,          // personal API token lookup, before the tenant is known
        ["Infrastructure/Identity/IdentityService.cs"] = 6,          // own memberships, names of the products they are limited to, new organisation, invitation token (reading it, claiming it), ever a member
        ["Infrastructure/Identity/IdpRoleMappingService.cs"] = 1,    // sign-in: the user's own memberships against mappings of their issuer
        ["Infrastructure/Integrations/DependencyTrackService.cs"] = 1, // scheduler: which mappings are due a sync
        ["Infrastructure/Intake/IntakeDesk.cs"] = 1,                 // public report form: whose random address it is, before the tenant is known
        ["Infrastructure/Integrations/JiraService.cs"] = 1,        // scheduler: which Jira connections are due a status read
        ["Infrastructure/Licensing/Licenses.cs"] = 1,              // the licence covers the instance: one total of active installations
        ["Infrastructure/Notifications/OrganisationMail.cs"] = 1,  // a person's own address: the mailbox of an organisation they belong to
        ["Infrastructure/Notifications/WebhookSweep.cs"] = 1,      // sweep: which tenants have webhooks; old signals and deliveries
        ["Infrastructure/Platform/DeniedAccess.cs"] = 1,             // one entry for refusals that were only counted; most have no tenant
        ["Infrastructure/Platform/Jobs.cs"] = 2,                     // claiming a job, dead-lettering abandoned ones
        ["Infrastructure/Platform/Operations.cs"] = 1,               // instance-wide queue and ingest counts
        ["Infrastructure/Platform/Outbox.cs"] = 1,                   // claiming an outbox message
    };

    /// <summary>Where a request of a member limited to products looks at the whole organisation (PSCP-149): docs/104 §4 says why each tells them nothing.</summary>
    private static readonly Dictionary<string, int> WholeOrganisation = new(StringComparer.Ordinal)
    {
        ["Infrastructure/Findings/ReleaseAssessments.cs"] = 1, // the row of a vulnerability that so far only another product had
        ["Infrastructure/Planning/CompanyPlanner.cs"] = 1, // the record of an approved plan of one campaign, written and never read back
    };

    [Fact]
    public void Every_cross_tenant_section_in_src_is_a_reviewed_one() => Matches(Section, Reviewed);

    [Fact]
    public void Every_step_outside_a_members_product_limit_is_a_reviewed_one() => Matches(new(@"\.WholeOrganisation\(\)", RegexOptions.Compiled), WholeOrganisation);

    private static void Matches(Regex section, Dictionary<string, int> reviewed)
    {
        var src = Path.Combine(Root(), "src");
        var found = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.EndsWith($"Identity{Path.DirectorySeparatorChar}TenantScope.cs", StringComparison.Ordinal))
            .Select(f => (File: Path.GetRelativePath(src, f).Replace(Path.DirectorySeparatorChar, '/'),
                Count: File.ReadLines(f).Count(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && section.IsMatch(l))))
            .Where(x => x.Count > 0)
            .ToDictionary(x => x.File, x => x.Count, StringComparer.Ordinal);

        Assert.Equal(reviewed.OrderBy(p => p.Key, StringComparer.Ordinal), found.OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
