// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import App from './App';
import { currentPage, moveToLanguage, PageProvider } from './page';
import '@fontsource-variable/inter/index.css';
import './styles.css';
import './stage.css';

const page = currentPage();
if (!moveToLanguage(page)) {
  const root = document.getElementById('root')!;
  // the build leaves the page's text in the root for crawlers (scripts/prerender.mjs); the live page replaces it
  root.textContent = '';
  root.removeAttribute('data-pre');
  createRoot(root).render(
    <StrictMode>
      <PageProvider value={page}><App /></PageProvider>
    </StrictMode>,
  );
}
