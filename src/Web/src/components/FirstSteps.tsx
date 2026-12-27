// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Fleet } from '../api/fleet';
import { listMembers, type Membership } from '../api/identity';
import { listProducts } from '../api/products';
import { listSources } from '../api/sources';
import { useGuide } from '../guide/GuideProvider';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

const steps = [
  { key: 'approver', href: '/administration/members', guide: 'team' },
  { key: 'product', href: '/products', guide: 'product' },
  { key: 'installations', href: '/installations/new', guide: 'add-installation' },
  { key: 'source', href: '/integrations', guide: 'source' },
  { key: 'release', href: '/products', guide: 'product' },
  { key: 'evidence', href: '/installations', guide: 'source-check' },
] as const;
type StepKey = (typeof steps)[number]['key'];
type Done = Record<StepKey, boolean>;

export type FirstStepsClient = {
  listMembers: typeof listMembers;
  listProducts: typeof listProducts;
  listSources: typeof listSources;
};

/** What an administrator of a new organisation still has to do, read from the records themselves (PSCP-116). Null while unknown. */
export function useFirstSteps(tenant: Membership | null, fleet: Fleet | null, client: FirstStepsClient): Done | null {
  const [done, setDone] = useState<Done | null>(null);
  const tenantId = tenant?.roles.includes('administrator') ? tenant.tenantId : null;
  useEffect(() => {
    if (!tenantId || !fleet) return;
    const controller = new AbortController();
    Promise.all([
      client.listMembers(tenantId, controller.signal),
      client.listProducts(tenantId, false, null, controller.signal),
      client.listSources(tenantId, controller.signal),
    ]).then(
      ([members, products, sources]) =>
        setDone({
          approver: members.some((m) => m.status === 'active' && m.roles.includes('security-manager')),
          product: products.items.length > 0,
          installations: fleet.installations > 0,
          source: sources.some((s) => s.status === 'active'),
          release: products.items.some((p) => p.releaseCount > 0),
          // Outdated or contradictory evidence arrived too: the way works, and the fleet panel says what is wrong.
          evidence: fleet.nodesFresh > 0 || fleet.freshness.fresh + fleet.freshness.stale + fleet.freshness.conflict > 0,
        }),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenantId, fleet]);
  return done;
}

export const firstStepsOpen = (done: Done | null) => done !== null && steps.some((s) => !done[s.key]);

export function FirstSteps({ done }: { done: Done }) {
  const { t } = useI18n();
  const guide = useGuide();
  const left = steps.filter((s) => !done[s.key]).length;
  return (
    <section className="panel" aria-labelledby="first-steps-title">
      <div>
        <h2 id="first-steps-title">{t('steps.title')}</h2>
        <p className="hint">{t('steps.lead').replace('{left}', String(left)).replace('{all}', String(steps.length))}</p>
      </div>
      <ul className="first-steps">
        {steps.map((s) => (
          <li key={s.key} className="first-steps__item">
            <span className={done[s.key] ? 'status status-ok' : 'status status-review'}>{t(done[s.key] ? 'steps.done' : 'steps.open')}</span>
            <span>
              <Link href={s.href}>{t(`steps.${s.key}` as MessageKey)}</Link>
              <span className="hint block">{t(`steps.${s.key}Lead` as MessageKey)}</span>
              {guide && !done[s.key] && (
                <button type="button" className="link-button" onClick={() => guide.start(s.guide)}>
                  {t('guide.showHow')}
                </button>
              )}
            </span>
          </li>
        ))}
      </ul>
    </section>
  );
}
