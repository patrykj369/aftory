// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Membership } from './api/identity';
import { useEffect } from 'react';
import { AppShell } from './components/AppShell';
import { ProductLimitNotice, WholeOrganisationOnly } from './components/ProductAccess';
import { LicenseNotice } from './components/LicenseNotice';
import { UpdateNotice } from './components/UpdateNotice';
import { GuideProvider } from './guide/GuideProvider';
import { useI18n } from './i18n/I18nProvider';
import { About } from './pages/About';
import { AcceptInvitation } from './pages/AcceptInvitation';
import { ActionCatalog } from './pages/ActionCatalog';
import { AddInstallation } from './pages/AddInstallation';
import { AiAssistant } from './pages/AiAssistant';
import { AiSettings } from './pages/AiSettings';
import { CampaignDetail } from './pages/CampaignDetail';
import { Campaigns } from './pages/Campaigns';
import { Audit } from './pages/Audit';
import { Customers } from './pages/Customers';
import { CustomerDetail } from './pages/CustomerDetail';
import { CustomerViewPreview } from './pages/CustomerViewPreview';
import { DependencyTrackPanel } from './pages/DependencyTrack';
import { JiraPanel } from './pages/Jira';
import { Evidence } from './pages/Evidence';
import { OfflineReports } from './pages/OfflineReports';
import { ExploitData } from './pages/ExploitData';
import { VulnerabilityMonitoring, VulnerabilitySources } from './pages/VulnerabilityMonitoring';
import { Cra, CraCaseDetail } from './pages/Cra';
import { FleetReports } from './pages/FleetReports';
import { Guide } from './pages/Guide';
import { InstallationDetail } from './pages/InstallationDetail';
import { AddKnownIssue } from './pages/AddKnownIssue';
import { KnownIssuePage } from './pages/KnownIssueDetail';
import { KnownIssues } from './pages/KnownIssues';
import { InstallationImport } from './pages/InstallationImport';
import { Installations } from './pages/Installations';
import { LicensePage } from './pages/License';
import { MailSettings } from './pages/MailSettings';
import { Members } from './pages/Members';
import { ApiTokens } from './pages/ApiTokens';
import { CustomerNoticeDetailPage, CustomerNotices } from './pages/CustomerNotices';
import { SecurityAlertDetail, SecurityAlerts } from './pages/SecurityAlerts';
import { AlertSettings } from './pages/AlertSettings';
import { MyAlerts } from './pages/MyAlerts';
import { Overview } from './pages/Overview';
import { MyPassword, NewPassword } from './pages/Password';
import { ConnectProduct } from './pages/ConnectProduct';
import { ProductDetail } from './pages/ProductDetail';
import { Products } from './pages/Products';
import { Questions } from './pages/Questions';
import { ReportSummary } from './pages/ReportSummary';
import { PublicAdvisories, PublicAdvisoryPage, PublicAdvisorySettings } from './pages/PublicAdvisories';
import { PublicReportForm } from './pages/PublicReportForm';
import { ReleaseDetail } from './pages/ReleaseDetail';
import { Settings } from './pages/Settings';
import { SourceDetail } from './pages/SourceDetail';
import { EvidencePolicyPage, Sources } from './pages/Sources';
import { CustomerScanDetail, CustomerScans } from './pages/CustomerScans';
import { Drill } from './pages/Drill';
import { Flows } from './pages/Flows';
import { GapPlanner } from './pages/GapPlanner';
import { Teams } from './pages/Teams';
import { TechnicalFilePage } from './pages/TechnicalFile';
import { PatchStrategiesPage } from './pages/PatchStrategiesPage';
import { UpgradePlanPage } from './pages/UpgradePlanPage';
import { UpgradeReadinessPage } from './pages/UpgradeReadinessPage';
import { Versions } from './pages/Versions';
import { EnvironmentSettings } from './pages/EnvironmentSettings';
import { Vulnerabilities } from './pages/Vulnerabilities';
import { VulnerabilityIntake } from './pages/VulnerabilityIntake';
import { VulnerabilityReportDetail, VulnerabilityReports } from './pages/VulnerabilityReports';
import { NoOrganisation, PageMissing, SessionProblem, SignIn } from './pages/SignIn';
import { closedTo, inSettings } from './navigation';
import { currentSearch, navigate, usePath } from './router';
import { hasAnyRole, useSession } from './session/SessionProvider';

/** The planner of the whole organisation; an old address that names a campaign leads to the plan of that campaign. */
function GapPlannerPage({ tenant }: { tenant: Membership }) {
  const id = new URLSearchParams(currentSearch()).get('campaignId');
  return id ? <Moved to={`/campaigns/${encodeURIComponent(id)}?tab=plan`} /> : <GapPlanner tenant={tenant} />;
}

/** A screen that became a part of another one keeps its address. */
function Moved({ to }: { to: string }) {
  useEffect(() => navigate(to, { replace: true }), [to]);
  return null;
}

export function App() {
  const path = usePath();
  const { t } = useI18n();
  const { session, selectTenant, refresh, signIn, signOut } = useSession();

  if (path === '/invite') return <AcceptInvitation />;
  if (path === '/new-password') return <NewPassword />;
  // An organisation's public report form (PSCP-099): the same page for everybody, signed in or not.
  const formKey = /^\/report\/([0-9a-z]{1,100})$/i.exec(path)?.[1];
  if (formKey) return <PublicReportForm formKey={formKey} />;
  if (session.kind === 'loading') {
    return (
      <p className="boot" role="status">
        {t('session.loading')}
      </p>
    );
  }
  if (session.kind === 'error') return <SessionProblem onRetry={refresh} />;
  if (session.kind === 'anonymous') {
    const failed = new URLSearchParams(currentSearch()).get('login') === 'failed';
    return <SignIn failed={failed} onSignIn={() => signIn(failed ? '/' : undefined)} onSignedIn={refresh} />;
  }

  const { me, tenant } = session;
  const productId = /^\/products\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const connectId = /^\/products\/([0-9a-f-]{36})\/connect$/i.exec(path)?.[1];
  const releaseId = /^\/releases\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const technicalFileId = /^\/releases\/([0-9a-f-]{36})\/technical-file$/i.exec(path)?.[1];
  const customerId = /^\/customers\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const customerViewId = /^\/customers\/([0-9a-f-]{36})\/customer-view$/i.exec(path)?.[1];
  const planId = /^\/upgrade-plans\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const installationId = /^\/installations\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const sourceId = /^\/integrations\/sources\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const knownIssueId = /^\/known-issues\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const evidenceId = /^\/evidence\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const campaignId = /^\/campaigns\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const craCaseId = /^\/cra\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const alertId = /^\/security-alerts\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const reportId = /^\/vulnerability-reports\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const publicAdvisoryId = /^\/public-advisories\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const scanId = /^\/customer-scans\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const noticeId = /^\/customer-notices\/([0-9a-f-]{36})$/i.exec(path)?.[1];
  const canSeeSources = hasAnyRole(tenant, 'administrator', 'security-manager');
  let page = <PageMissing />;
  if (!tenant) page = <NoOrganisation />;
  else if (closedTo(tenant, path)) page = <WholeOrganisationOnly />;
  else if (path === '/') page = <Overview key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/products') page = <Products key={tenant.tenantId} tenant={tenant} />;
  else if (connectId) page = <ConnectProduct key={`${tenant.tenantId}:${connectId}`} tenant={tenant} productId={connectId} />;
  else if (productId) page = <ProductDetail key={`${tenant.tenantId}:${productId}`} tenant={tenant} productId={productId} />;
  else if (releaseId) page = <ReleaseDetail key={`${tenant.tenantId}:${releaseId}`} tenant={tenant} releaseId={releaseId} />;
  else if (technicalFileId) page = <TechnicalFilePage key={`${tenant.tenantId}:${technicalFileId}`} tenant={tenant} releaseId={technicalFileId} />;
  else if (path === '/installations') page = <Installations key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/customers') page = <Customers key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/installations/upgrades') page = <UpgradeReadinessPage key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/installations/versions') page = <Versions key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/installations/new') page = <AddInstallation key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/installations/import') page = <InstallationImport key={tenant.tenantId} tenant={tenant} />;
  else if (customerViewId) page = <CustomerViewPreview key={`${tenant.tenantId}:${customerViewId}`} tenant={tenant} customerId={customerViewId} />;
  else if (customerId) page = <CustomerDetail key={`${tenant.tenantId}:${customerId}`} tenant={tenant} customerId={customerId} />;
  else if (planId) page = <UpgradePlanPage key={`${tenant.tenantId}:${planId}`} tenant={tenant} planId={planId} />;
  else if (installationId) page = <InstallationDetail key={`${tenant.tenantId}:${installationId}`} tenant={tenant} installationId={installationId} />;
  else if (path === '/questions') page = <Questions key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/report-summary') page = <ReportSummary key={tenant.tenantId} tenant={tenant} />;
  // The two lists of installations became one (PSCP-139); its filters kept their names.
  else if (path === '/fleet') page = <Moved to={`/installations${currentSearch()}`} />;
  else if (path === '/fleet/reports') page = <FleetReports key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/vulnerabilities') page = <Vulnerabilities key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/known-issues') page = <KnownIssues key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/known-issues/new') page = <AddKnownIssue key={tenant.tenantId} tenant={tenant} />;
  else if (knownIssueId) page = <KnownIssuePage key={`${tenant.tenantId}:${knownIssueId}`} tenant={tenant} issueId={knownIssueId} />;
  else if (evidenceId) page = <Evidence key={`${tenant.tenantId}:${evidenceId}`} tenant={tenant} evidenceId={evidenceId} />;
  else if (path === '/planner') page = <GapPlannerPage key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/teams') page = <Teams key={tenant.tenantId} tenant={tenant} userId={me.user.id} />;
  else if (path === '/flows' && hasAnyRole(tenant, 'administrator', 'security-manager')) page = <Flows key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/drill') page = <Drill key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/campaigns') page = <Campaigns key={tenant.tenantId} tenant={tenant} />;
  else if (campaignId) page = <CampaignDetail key={`${tenant.tenantId}:${campaignId}`} tenant={tenant} campaignId={campaignId} />;
  else if (path === '/integrations' && canSeeSources)
    page = (
      <>
        <Sources key={tenant.tenantId} tenant={tenant} />
        <DependencyTrackPanel key={`dtrack:${tenant.tenantId}`} tenant={tenant} />
        <JiraPanel key={`jira:${tenant.tenantId}`} tenant={tenant} />
      </>
    );
  else if (sourceId && canSeeSources) page = <SourceDetail key={`${tenant.tenantId}:${sourceId}`} tenant={tenant} sourceId={sourceId} />;
  else if (path === '/administration/members' && hasAnyRole(tenant, 'administrator', 'security-manager'))
    page = <Members key={tenant.tenantId} tenant={tenant} currentUserId={me.user.id} onOwnRolesChanged={refresh} />;
  else if (path === '/administration/mail' && hasAnyRole(tenant, 'administrator'))
    page = <MailSettings key={tenant.tenantId} tenant={tenant} email={me.user.email} />;
  else if (path === '/administration/audit' && hasAnyRole(tenant, 'administrator', 'security-manager')) page = <Audit key={tenant.tenantId} tenant={tenant} />;
  // Webhooks are a part of the alert settings since PSCP-132.
  else if (path === '/administration/notifications') page = <Moved to="/administration/alert-rules" />;
  else if (path === '/administration/license' && hasAnyRole(tenant, 'administrator')) page = <LicensePage key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/administration/ai' && hasAnyRole(tenant, 'administrator')) page = <AiSettings key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/vulnerability-reports' && canSeeSources) page = <VulnerabilityReports key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/vulnerability-reports/settings' && canSeeSources) page = <VulnerabilityIntake key={tenant.tenantId} tenant={tenant} />;
  else if (reportId && canSeeSources) page = <VulnerabilityReportDetail key={`${tenant.tenantId}:${reportId}`} tenant={tenant} reportId={reportId} />;
  else if (path === '/cra') page = <Cra key={tenant.tenantId} tenant={tenant} />;
  else if (craCaseId) page = <CraCaseDetail key={`${tenant.tenantId}:${craCaseId}`} tenant={tenant} caseId={craCaseId} />;
  else if (path === '/exploit-data') page = <ExploitData key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/vulnerability-monitoring') page = <VulnerabilityMonitoring key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/offline-reports' && hasAnyRole(tenant, 'administrator', 'security-manager', 'operator'))
    page = <OfflineReports key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/security-alerts') page = <SecurityAlerts key={tenant.tenantId} tenant={tenant} />;
  else if (alertId) page = <SecurityAlertDetail key={`${tenant.tenantId}:${alertId}`} tenant={tenant} alertId={alertId} />;
  else if (path === '/customer-scans') page = <CustomerScans key={tenant.tenantId} tenant={tenant} />;
  else if (scanId) page = <CustomerScanDetail key={`${tenant.tenantId}:${scanId}`} tenant={tenant} scanId={scanId} />;
  else if (path === '/customer-notices') page = <CustomerNotices key={tenant.tenantId} tenant={tenant} />;
  else if (noticeId) page = <CustomerNoticeDetailPage key={`${tenant.tenantId}:${noticeId}`} tenant={tenant} noticeId={noticeId} />;
  else if (path === '/public-advisories') page = <PublicAdvisories key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/public-advisories/settings') page = <PublicAdvisorySettings key={tenant.tenantId} tenant={tenant} />;
  else if (publicAdvisoryId) page = <PublicAdvisoryPage key={`${tenant.tenantId}:${publicAdvisoryId}`} tenant={tenant} advisoryId={publicAdvisoryId} />;
  else if (path === '/administration/alert-rules' && hasAnyRole(tenant, 'administrator', 'security-manager'))
    page = <AlertSettings key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/account/alerts') page = <MyAlerts key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/account/password' && (me.user.signedInWith === 'password' || me.user.domainAccount)) page = <MyPassword user={me.user} />;
  else if (path === '/api-tokens') page = <ApiTokens key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/ai-assistant') page = <AiAssistant key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/about') page = <About />;
  else if (path === '/settings') page = <Settings tenant={tenant} />;
  else if (path === '/patch-strategies') page = <PatchStrategiesPage key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/settings/environment') page = <EnvironmentSettings key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/settings/actions') page = <ActionCatalog key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/settings/vulnerability-sources') page = <VulnerabilitySources key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/settings/evidence-policy' && canSeeSources) page = <EvidencePolicyPage key={tenant.tenantId} tenant={tenant} />;
  else if (path === '/guide') page = <Guide />;

  const shell = (
    <AppShell path={path} me={me} tenant={tenant} onSelectTenant={selectTenant} onSignOut={signOut}>
      <UpdateNotice />
      {tenant && hasAnyRole(tenant, 'administrator') && path !== '/administration/license' && (
        <LicenseNotice key={`license-${tenant.tenantId}`} tenant={tenant} />
      )}
      {tenant && !inSettings(path) && !closedTo(tenant, path) && !['/account/password', '/guide'].includes(path) && <ProductLimitNotice tenant={tenant} />}
      {page}
    </AppShell>
  );
  // Somebody without an organisation has no screens to be led through.
  if (!tenant) return shell;
  return (
    <GuideProvider key={me.user.id} path={path} roles={tenant.roles} limited={!!tenant.products} userId={me.user.id}>
      {shell}
    </GuideProvider>
  );
}
