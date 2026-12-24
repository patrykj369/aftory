// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Build-time render of every page to HTML (scripts/prerender.mjs writes the files).
import { renderToString } from 'react-dom/server';
import App from './App';
import TextPage from './TextPage';
import { routes, type Route } from './allRoutes';
import { feed, headTags, robots, securityTxt, sitemap } from './head';
import { PageProvider } from './page';

export { feed, headTags, robots, routes, securityTxt, sitemap };
export const render = (r: Route): string => renderToString(<PageProvider value={r}>{r.page === 'home' ? <App /> : <TextPage />}</PageProvider>);
