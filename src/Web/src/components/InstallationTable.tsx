// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Installation } from '../api/installedBase';
import type { Standing } from '../api/fleet';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { StandingCell } from './Standing';
import { TopologyBadge, UnitStatusBadge } from './InstalledBase';

/** Installations with the facts that decide scope: status, nodes in scope and topology state. */
export function InstallationTable({
  items,
  showCustomer,
  standings,
}: {
  items: Installation[];
  showCustomer?: boolean;
  /** Known vulnerabilities by installation; the column is there only when somebody asked for them. */
  standings?: ReadonlyMap<string, Standing | null>;
}) {
  const { t } = useI18n();
  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('base.installation')}</th>
            {showCustomer && <th scope="col">{t('base.customer')}</th>}
            {standings && <th scope="col">{t('dash.group.vulnerability')}</th>}
            <th scope="col">{t('base.product')}</th>
            <th scope="col">{t('base.environment')}</th>
            <th scope="col">{t('base.nodesInScope')}</th>
            <th scope="col">{t('base.topology')}</th>
            <th scope="col">{t('products.status')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((i) => (
            <tr key={i.id} className={i.inScope ? undefined : 'is-muted'}>
              <td data-label={t('base.installation')} className="mono">
                <Link href={`/installations/${i.id}`}>{i.externalId}</Link>
              </td>
              {showCustomer && (
                <td data-label={t('base.customer')}>
                  <Link href={`/customers/${i.customerId}`}>{i.customerName}</Link>
                </td>
              )}
              {standings && (
                <td data-label={t('dash.group.vulnerability')}>
                  <StandingCell standing={standings.get(i.id)} />
                </td>
              )}
              <td data-label={t('base.product')}>
                <Link href={`/products/${i.productId}`}>{i.productName}</Link>
              </td>
              <td data-label={t('base.environment')}>{t(`environment.${i.environment}` as MessageKey)}</td>
              <td data-label={t('base.nodesInScope')}>{i.nodesInScope}</td>
              <td data-label={t('base.topology')}>
                <TopologyBadge topology={i.topology} />
              </td>
              <td data-label={t('products.status')}>
                <UnitStatusBadge status={i.status} of="installation" />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
