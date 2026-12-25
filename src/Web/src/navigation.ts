// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Membership } from './api/identity';
import type { MessageKey } from './i18n/messages';
import { hasAnyRole } from './session/SessionProvider';

export interface Entry {
  key: MessageKey;
  href: string;
  /** Deeper pages that belong to the entry, such as a product's releases. */
  prefixes?: string[];
  visible?: (tenant: Membership | null) => boolean;
}

export interface MenuEntry extends Entry {
  /** Screens of one subject, side by side at the top of the page. The first one is where the menu leads. */
  tabs?: Entry[];
}

export interface SettingsEntry extends Entry {
  hint: MessageKey;
}

const administrator = (t: Membership | null) => hasAnyRole(t, 'administrator');
const admins = (t: Membership | null) => hasAnyRole(t, 'administrator', 'security-manager');
const writers = (t: Membership | null) => hasAnyRole(t, 'administrator', 'security-manager', 'operator');

/**
 * The menu holds daily work only (PSCP-130, docs/63 §9); what is set up once is in the settings. Every screen keeps the
 * address it has always had. Visibility is only a convenience: the API enforces every role.
 */
export const menu: MenuEntry[] = [
  { key: 'nav.overview', href: '/' },
  {
    key: 'nav.vulnerabilities',
    href: '/vulnerabilities',
    prefixes: ['/evidence/'],
    tabs: [
      { key: 'nav.tab.vulnerabilities', href: '/vulnerabilities' },
      { key: 'nav.securityAlerts', href: '/security-alerts', prefixes: ['/security-alerts/'] },
      { key: 'nav.monitoring', href: '/vulnerability-monitoring' },
    ],
  },
  // The verification plan is a tab of its campaign (PSCP-131); /planner leads there.
  { key: 'nav.campaigns', href: '/campaigns', prefixes: ['/campaigns/', '/planner'] },
  {
    key: 'nav.customers',
    href: '/installations',
    prefixes: ['/installations/', '/customers/'],
    tabs: [
      { key: 'nav.installations', href: '/installations' },
      { key: 'nav.customerList', href: '/customers', prefixes: ['/customers/'] },
      { key: 'nav.versions', href: '/installations/versions' },
      { key: 'nav.fleetReports', href: '/fleet/reports' },
      { key: 'nav.offlineReports', href: '/offline-reports', visible: writers },
    ],
  },
  { key: 'nav.products', href: '/products', prefixes: ['/products/', '/releases/'] },
  {
    key: 'nav.notices',
    href: '/customer-notices',
    prefixes: ['/customer-notices/'],
    tabs: [
      { key: 'nav.customerNotices', href: '/customer-notices' },
      { key: 'nav.publicAdvisories', href: '/public-advisories', prefixes: ['/public-advisories/'] },
    ],
  },
  { key: 'nav.reports', href: '/vulnerability-reports', prefixes: ['/vulnerability-reports/'], visible: admins },
  { key: 'nav.cra', href: '/cra', prefixes: ['/cra/'] },
];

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
      { key: 'nav.apiTokens', hint: 'settings.hint.apiTokens', href: '/api-tokens' },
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

export const settingsEntry: Entry = { key: 'nav.settings', href: '/settings' };

export const sees = (tenant: Membership | null, { visible }: Entry) => !visible || visible(tenant);

export const isAt = (path: string, { href, prefixes }: Entry) => path === href || (prefixes ?? []).some((p) => path.startsWith(p));

/** The menu entry a page belongs to, itself or through one of its tabs. */
export const isWithin = (path: string, entry: MenuEntry) => isAt(path, entry) || (entry.tabs ?? []).some((s) => isAt(path, s));

export const inSettings = (path: string) => path === settingsEntry.href || settings.some((g) => g.entries.some((e) => isAt(path, e)));
