// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { getWaiting, type WaitingCounts } from '../api/reports';

/** The numbers in the menu are read again when a person moves on, but not more often than this. */
export const freshMs = 20_000;

/** What waits in each part of the menu (PSCP-144). A failed read shows no number rather than an old one. */
export function useWaiting(tenantId: string | undefined, path: string): WaitingCounts | null {
  const [counts, setCounts] = useState<{ tenantId: string; value: WaitingCounts } | null>(null);
  const read = useRef<{ tenantId: string; at: number } | null>(null);

  useEffect(() => {
    if (!tenantId) return;
    const refresh = () => {
      const last = read.current;
      if (last?.tenantId === tenantId && Date.now() - last.at < freshMs) return;
      read.current = { tenantId, at: Date.now() };
      getWaiting(tenantId).then(
        (value) => setCounts({ tenantId, value }),
        () => setCounts(null),
      );
    };
    refresh();
    window.addEventListener('focus', refresh);
    return () => window.removeEventListener('focus', refresh);
  }, [tenantId, path]);

  return counts && counts.tenantId === tenantId ? counts.value : null;
}
