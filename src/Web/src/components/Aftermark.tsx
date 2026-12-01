// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Canonical Aftermark geometry (assets/aftermark.svg) in the Cobalt palette.
export function Aftermark({ size = 28 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 48 48" fill="none" aria-hidden="true" focusable="false">
      <path fill="var(--accent)" d="M5 40 20 8h9L14 40H5Zm15-4 10-21 13 25h-9l-5-10-3 6h-6Z" />
      <path d="M15 40h8l2-4h-8l-2 4Z" fill="var(--accent-fill)" />
    </svg>
  );
}

// Afi Peak, idle (assets/mascot/afi-idle.svg). Only for quiet empty states (docs/13).
export function AfiIdle({ size = 72 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 160 160" aria-hidden="true" focusable="false">
      <path
        d="M80 27 C102 27 134 60 136 83 C140 111 115 123 80 123 C45 123 20 111 24 83 C26 60 58 27 80 27Z"
        fill="var(--accent)"
      />
      <g fill="var(--ink)">
        <rect x="57" y="73" width="11" height="19" rx="5.5" />
        <rect x="92" y="73" width="11" height="19" rx="5.5" />
      </g>
    </svg>
  );
}
