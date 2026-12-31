// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Membership } from './api/identity';
import type { WaitingCounts } from './api/reports';
import type { IconName } from './components/NavIcon';
import type { MessageKey } from './i18n/messages';
import { hasAnyRole, isLimited } from './session/SessionProvider';

export interface Entry {
  key: MessageKey;
  href: string;
  /** Deeper pages that belong to the entry, such as a product's releases. */
  prefixes?: string[];
  visible?: (tenant: Membership | null) => boolean;
}

export interface MenuEntry extends Entry {
  icon: IconName;
  /** The number beside the entry: what waits there (docs/63 §9). */
  waiting?: keyof WaitingCounts;
  /** Screens of one subject, side by side at the top of the page. The first one is where the menu leads. */
  tabs?: Entry[];
}

export interface SettingsEntry extends Entry {
  hint: MessageKey;
}

const administrator = (t: Membership | null) => hasAnyRole(t, 'administrator');
const admins = (t: Membership | null) => hasAnyRole(t, 'administrator', 'security-manager');
const writers = (t: Membership | null) => hasAnyRole(t, 'administrator', 'security-manager', 'operator');

export interface MenuGroup {
  /** The first group has no name: the overview speaks for itself. */
  key?: MessageKey;
  entries: MenuEntry[];
}

/**
 * The menu holds daily work only, in groups that are always open (PSCP-144, docs/63 §9); what is set up once is in the
 * settings. Every screen keeps the address it has always had. Visibility is only a convenience: the API enforces every role.
 */
export const menuGroups: MenuGroup[] = [
  { entries: [{ key: 'nav.overview', href: '/', icon: 'overview' }] },
  {
    key: 'nav.group.respond',
    entries: [
      { key: 'nav.securityAlerts', href: '/security-alerts', prefixes: ['/security-alerts/'], icon: 'alerts', waiting: 'alerts' },
      { key: 'nav.teams', href: '/teams', icon: 'teams' },
      { key: 'nav.flows', href: '/flows', icon: 'flows', visible: admins },
      {
        key: 'nav.vulnerabilities',
        href: '/vulnerabilities',
        prefixes: ['/evidence/', '/known-issues/'],
        icon: 'vulnerabilities',
        tabs: [
          { key: 'nav.tab.vulnerabilities', href: '/vulnerabilities' },
          { key: 'nav.knownIssues', href: '/known-issues' },
          { key: 'nav.monitoring', href: '/vulnerability-monitoring' },
        ],
      },
      { key: 'nav.campaigns', href: '/campaigns', prefixes: ['/campaigns/', '/patch-strategies'], icon: 'campaigns', waiting: 'campaigns' },
      { key: 'nav.planner', href: '/planner', icon: 'planner' },
      { key: 'nav.drill', href: '/drill', icon: 'drill' },
    ],
  },
  {
    key: 'nav.group.base',
    entries: [
      { key: 'nav.products', href: '/products', prefixes: ['/products/', '/releases/'], icon: 'products' },
      { key: 'nav.customerList', href: '/customers', prefixes: ['/customers/', '/upgrade-plans/'], icon: 'customers' },
      {
        key: 'nav.installations',
        href: '/installations',
        prefixes: ['/installations/'],
        icon: 'installations',
        tabs: [
          { key: 'nav.tab.installations', href: '/installations' },
          { key: 'nav.versions', href: '/installations/versions' },
          { key: 'nav.upgrades', href: '/installations/upgrades' },
          { key: 'nav.offlineReports', href: '/offline-reports', visible: writers },
        ],
      },
      { key: 'nav.fleetReports', href: '/fleet/reports', icon: 'reports' },
    ],
  },
  {
    key: 'nav.group.inform',
    entries: [
      { key: 'nav.customerScans', href: '/customer-scans', prefixes: ['/customer-scans/'], icon: 'scans' },
      { key: 'nav.customerNotices', href: '/customer-notices', prefixes: ['/customer-notices/'], icon: 'notices' },
      { key: 'nav.publicAdvisories', href: '/public-advisories', prefixes: ['/public-advisories/'], icon: 'advisories' },
      {
        key: 'nav.reports',
        href: '/vulnerability-reports',
        prefixes: ['/vulnerability-reports/'],
        icon: 'intake',
        waiting: 'reports',
        visible: admins,
      },
      { key: 'nav.cra', href: '/cra', prefixes: ['/cra/'], icon: 'cra', waiting: 'cra' },
    ],
  },
];

export const menu: MenuEntry[] = menuGroups.flatMap((g) => g.entries);

export const settings: { key: MessageKey; entries: SettingsEntry[] }[] = [
  {
    key: 'settings.group.sources',
    entries: [
      { key: 'nav.integrations', hint: 'settings.hint.integrations', href: '/integrations', prefixes: ['/integrations/'], visible: admins },
      { key: 'nav.vulnerabilitySources', hint: 'settings.hint.vulnerabilitySources', href: '/settings/vulnerability-sources' },
      { key: 'nav.exploitData', hint: 'settings.hint.exploitData', href: '/exploit-data' },
    ],
  },
  {
    key: 'settings.group.rules',
    entries: [
      { key: 'nav.actionCatalog', hint: 'settings.hint.actionCatalog', href: '/settings/actions' },
      { key: 'nav.environment', hint: 'settings.hint.environment', href: '/settings/environment' },
      { key: 'nav.evidencePolicy', hint: 'settings.hint.evidencePolicy', href: '/settings/evidence-policy', visible: admins },
    ],
  },
  {
    key: 'settings.group.alerts',
    entries: [
      {
        key: 'nav.alertRules',
        hint: 'settings.hint.alertRules',
        href: '/administration/alert-rules',
        prefixes: ['/administration/notifications'],
        visible: admins,
      },
      { key: 'nav.myAlerts', hint: 'settings.hint.myAlerts', href: '/account/alerts' },
    ],
  },
  {
    key: 'settings.group.organisation',
    entries: [
      { key: 'nav.members', hint: 'settings.hint.members', href: '/administration/members', visible: admins },
      {
        key: 'nav.mail',
        hint: 'settings.hint.mail',
        href: '/administration/mail',
        visible: administrator,
      },
      { key: 'nav.apiTokens', hint: 'settings.hint.apiTokens', href: '/api-tokens' },
      { key: 'nav.aiAssistant', hint: 'settings.hint.aiAssistant', href: '/ai-assistant' },
      { key: 'nav.ai', hint: 'settings.hint.ai', href: '/administration/ai', visible: administrator },
      { key: 'nav.audit', hint: 'settings.hint.audit', href: '/administration/audit', visible: admins },
    ],
  },
  {
    key: 'settings.group.instance',
    entries: [
      { key: 'nav.license', hint: 'settings.hint.license', href: '/administration/license', visible: administrator },
      { key: 'nav.about', hint: 'settings.hint.about', href: '/about' },
    ],
  },
];

export const settingsEntry: MenuEntry = { key: 'nav.settings', href: '/settings', icon: 'settings' };

/** Screens about the organisation as a whole, which nobody limited to chosen products can open (PSCP-149, docs/104). */
const wholeOrganisation = [
  /^\/(customer-scans|flows|integrations|offline-reports|vulnerability-reports|administration)(\/|$)/,
  /^\/installations\/import$/,
  /^\/products\/[^/]+\/connect$/,
  /^\/customers\/[^/]+\/customer-view$/,
];

export const isWholeOrganisation = (path: string) => wholeOrganisation.some((p) => p.test(path));

export const closedTo = (tenant: Membership | null, path: string) => isLimited(tenant) && isWholeOrganisation(path);

export const sees = (tenant: Membership | null, { visible, href }: Entry) => (!visible || visible(tenant)) && !closedTo(tenant, href);

export const isAt = (path: string, { href, prefixes }: Entry) => path === href || (prefixes ?? []).some((p) => path.startsWith(p));

/** The menu entry a page belongs to, itself or through one of its tabs. */
export const isWithin = (path: string, entry: MenuEntry) => isAt(path, entry) || (entry.tabs ?? []).some((s) => isAt(path, s));

export const inSettings = (path: string) => path === settingsEntry.href || settings.some((g) => g.entries.some((e) => isAt(path, e)));
