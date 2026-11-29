// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { InstallationState } from '../demo/ledger';
import type { Copy } from '../i18n';

export function StatusIcon({ state, size = 14 }: { state: InstallationState; size?: number }) {
  const common = { width: size, height: size, viewBox: '0 0 16 16', 'aria-hidden': true, focusable: false } as const;
  switch (state) {
    case 'affected':
      return <svg {...common}><path d="M8 1.5 15 14H1L8 1.5Z" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinejoin="round" /><path d="M8 6v4M8 11.6v.4" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" /></svg>;
    case 'fixed':
      return <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="m5 8.2 2 2 4-4.3" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg>;
    case 'pending':
      return <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M8 4.6V8l2.2 1.6" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" /></svg>;
    case 'stale':
      return <svg {...common}><path d="M4 2h8M4 14h8M5 2c0 3 6 3 6 6s-6 3-6 6M11 2c0 3-6 3-6 6s6 3 6 6" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" /></svg>;
    case 'conflict':
      return <svg {...common}><path d="M2 5h10l-2.5-2.5M14 11H4l2.5 2.5" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg>;
    case 'partial':
      return <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" strokeDasharray="2.6 2.2" /></svg>;
    default:
      return <svg {...common}><circle cx="8" cy="8" r="6.4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M6.3 6.2a1.8 1.8 0 1 1 2.5 1.7c-.5.2-.8.6-.8 1.1v.3M8 11.4v.4" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" /></svg>;
  }
}

export function Status({ state, t, compact = false }: { state: InstallationState; t: Copy; compact?: boolean }) {
  return (
    <span className={`status status--${state}${compact ? ' status--compact' : ''}`}>
      <StatusIcon state={state} />
      {t.states[state]}
    </span>
  );
}
