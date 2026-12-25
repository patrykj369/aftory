// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState } from 'react';
import type { Membership } from '../api/identity';
import { hasAnyRole } from '../session/SessionProvider';
import { AlertRules } from './AlertRules';
import { ResponseTargets } from './ResponseTargets';
import { Webhooks } from './Notifications';

/** Alerts and notifications on one screen (docs/63 §11): who is told, on which channel, and the webhooks behind one of them. */
export function AlertSettings({ tenant }: { tenant: Membership }) {
  const [changed, setChanged] = useState(0);
  return (
    <>
      <AlertRules tenant={tenant} changed={changed} />
      <ResponseTargets tenant={tenant} />
      {hasAnyRole(tenant, 'administrator') && <Webhooks tenant={tenant} onChanged={() => setChanged((n) => n + 1)} />}
    </>
  );
}
