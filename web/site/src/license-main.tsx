// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import LicensePage from './components/LicensePage';
import '@fontsource-variable/inter/index.css';
import './styles.css';
import { smoothWheel } from './motion/smoothWheel';

const root = document.getElementById('root')!;
// the build leaves the page's text in the root for crawlers (scripts/prerender.mjs); the live page replaces it
root.textContent = '';
root.removeAttribute('data-pre');
smoothWheel();
createRoot(root).render(
  <StrictMode>
    <LicensePage />
  </StrictMode>,
);
