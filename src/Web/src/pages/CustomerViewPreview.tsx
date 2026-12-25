// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import { ApiError } from '../api/client';
import * as viewApi from '../api/customerView';
import type { CustomerViewPreview as Preview } from '../api/customerView';
import type { Membership } from '../api/identity';
import { CustomerViewContent } from '../components/CustomerViewContent';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

/** The customer's page as members see it before they hand out a link (PSCP-103): the same content, with what it keeps back. */
export function CustomerViewPreview({
  tenant,
  customerId,
  client = viewApi,
}: {
  tenant: Membership;
  customerId: string;
  client?: Pick<typeof viewApi, 'previewCustomerView'>;
}) {
  const { t } = useI18n();
  const [state, setState] = useState<Preview | 'loading' | 'missing' | 'failed'>('loading');

  useEffect(() => {
    const controller = new AbortController();
    client
      .previewCustomerView(tenant.tenantId, customerId, controller.signal)
      .then(setState, (e: unknown) => !controller.signal.aborted && setState(e instanceof ApiError && e.status === 404 ? 'missing' : 'failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId]);

  if (state === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (state === 'missing' || state === 'failed')
    return (
      <p className="notice" role="alert">
        {t(state === 'missing' ? 'base.customerMissing' : 'product.failed')}
      </p>
    );

  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/installations">{t('base.title')}</Link>
          <span aria-hidden="true"> / </span>
          <Link href={`/customers/${customerId}?tab=contact`}>{state.view.customer}</Link>
        </nav>
        <h1>{t('cview.previewTitle')}</h1>
        <p className="lead">{t('cview.previewLead')}</p>
      </header>
      {state.assessmentsHeldBack > 0 && <p className="notice">{t('cview.heldBack').replace('{n}', String(state.assessmentsHeldBack))}</p>}
      <CustomerViewContent view={state.view} />
    </>
  );
}
