// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Pages with text. The build has already rendered them, so the browser takes the
// markup over instead of drawing it again; the dev server sends an empty root.
import { StrictMode } from 'react';
import { createRoot, hydrateRoot } from 'react-dom/client';
import TextPage from './TextPage';
import { currentPage, moveToLanguage, PageProvider } from './page';
import '@fontsource-variable/inter/index.css';
import './styles.css';
import './pages.css';

const page = currentPage();
if (!moveToLanguage(page)) {
  const root = document.getElementById('root')!;
  const app = <StrictMode><PageProvider value={page}><TextPage /></PageProvider></StrictMode>;
  if (root.hasChildNodes()) hydrateRoot(root, app);
  else createRoot(root).render(app);
}
