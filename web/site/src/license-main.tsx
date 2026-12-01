// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import LicensePage from './components/LicensePage';
import '@fontsource-variable/inter/index.css';
import './styles.css';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <LicensePage />
  </StrictMode>,
);
