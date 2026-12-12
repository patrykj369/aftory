// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Build-time render of both pages to static HTML (see scripts/prerender.mjs), so
// the text is in the page for crawlers and readers without JavaScript. The
// browser does not hydrate it: main.tsx renders afresh into the same element.
import { renderToString } from 'react-dom/server';
import App from './App';
import LicensePage from './components/LicensePage';

export const renderHome = () => renderToString(<App />);
export const renderLicense = () => renderToString(<LicensePage />);
