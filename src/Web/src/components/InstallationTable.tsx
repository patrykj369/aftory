// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Installation } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { TopologyBadge, UnitStatusBadge } from './InstalledBase';

/** Installations with the facts that decide scope: status, nodes in scope and topology state. */
export function InstallationTable({ items, showCustomer }: { items: Installation[]; showCustomer?: boolean }) {
  const { t } = useI18n();
  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('base.installation')}</th>
            {showCustomer && <th scope="col">{t('base.customer')}</th>}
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
              <td data-label={t('base.product')}>
                <Link href={`/products/${i.productId}`}>{i.productName}</Link>
              </td>
              <td data-label={t('base.environment')}>{t(`environment.${i.environment}` as MessageKey)}</td>
              <td data-label={t('base.nodesInScope')}>{i.nodesInScope}</td>
              <td data-label={t('base.topology')}>
                <TopologyBadge topology={i.topology} />
              </td>
              <td data-label={t('products.status')}>
                <UnitStatusBadge status={i.status} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
