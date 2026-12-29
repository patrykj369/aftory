// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

/** One line drawing per menu entry, 20 by 20, in the colour of the text beside it. The words carry the meaning. */
const icons = {
  overview: 'M3.5 9.5 10 4l6.5 5.5M5.5 8v8h9V8M8.5 16v-4.5h3V16',
  alerts: 'M5.5 13.5V9a4.5 4.5 0 0 1 9 0v4.5l1.5 1.5h-12zM8.5 17.2h3M10 4.5V3',
  vulnerabilities: 'M10 3 4.5 5v4.6c0 3.4 2.3 6 5.5 7.4 3.2-1.4 5.5-4 5.5-7.4V5zM10 7v3.6M10 13.1v.1',
  campaigns: 'M5 17V3.5M5 4.5h9.5l-2 3.2 2 3.3H5',
  planner: 'M4 5.5h3.5M4 14.5h3.5M12.5 10H16M7.5 5.5c3.5 0 2 4.5 5 4.5M7.5 14.5c3.5 0 2-4.5 5-4.5',
  drill: 'M10 16.5a6.5 6.5 0 1 1 6.5-6.5M10 12.8A2.8 2.8 0 1 1 12.8 10M10 10l6-6M13.2 4.2v2.6h2.6',
  products: 'M10 3.2 16.2 6.6v6.8L10 16.8l-6.2-3.4V6.6zM3.8 6.6 10 10l6.2-3.4M10 10v6.8',
  customers:
    'M7.5 9.2a2.6 2.6 0 1 0 0-5.2 2.6 2.6 0 0 0 0 5.2zM2.8 16c.2-2.8 2-4.4 4.7-4.4s4.5 1.6 4.7 4.4M12.8 4.3a2.5 2.5 0 0 1 0 4.7M14.3 11.9c1.7.5 2.7 1.9 2.9 4.1',
  installations: 'M4 4h12v5H4zM4 11h12v5H4zM6.8 6.5h.1M6.8 13.5h.1M10 6.5h3.5M10 13.5h3.5',
  reports: 'M5.5 3h6l3 3v11h-9zM11.5 3v3h3M8 13.5v-2M10 13.5v-4M12 13.5v-1',
  scans: 'M9 15.5H4.5v-12h11V9M7 6.5h6M7 9.5h3M11.5 14l2 2 3.5-4',
  notices: 'M3.5 5h13v10h-13zM3.5 5.8 10 11l6.5-5.2',
  advisories: 'M4 8v4h2.5l5 3.5v-11L6.5 8zM14 7.5a3.5 3.5 0 0 1 0 5',
  intake: 'M3.5 11.5 5.5 4h9l2 7.5V16h-13zM3.5 11.5H7l1 2h4l1-2h3.5',
  cra: 'M10 17a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM10 6v4.2l2.8 1.8',
  flows: 'M3 4.5h5v4H3zM12 11.5h5v4h-5zM5.5 8.5v5H12M10 11.5l2 2-2 2',
  teams: 'M10 8.5A2.5 2.5 0 1 0 10 3.5a2.5 2.5 0 0 0 0 5zM5.5 16.5c.2-3.2 1.9-5 4.5-5s4.3 1.8 4.5 5zM3 9.5h1.5M15.5 9.5H17',
  settings: 'M4 6h7M14.5 6H16M4 14h1.5M9 14h7M12.8 7.8a1.8 1.8 0 1 0 0-3.6 1.8 1.8 0 0 0 0 3.6zM7.2 15.8a1.8 1.8 0 1 0 0-3.6 1.8 1.8 0 0 0 0 3.6z',
} as const;

export type IconName = keyof typeof icons;

export function NavIcon({ name }: { name: IconName }) {
  return (
    <svg className="nav-icon" viewBox="0 0 20 20" aria-hidden="true">
      <path d={icons[name]} />
    </svg>
  );
}
