// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { I18nCore } from '../i18n/core';
import { customerView } from '../i18n/customerView';
import { FilePage, PortalPage } from './Viewer';
import './fonts.css';
import '../styles.css';

const root = document.getElementById('root');
if (!root) throw new Error('Missing #root element');
const sealed = document.getElementById('snapshot')?.textContent?.trim();

createRoot(root).render(
  <StrictMode>
    <I18nCore catalog={customerView}>{sealed ? <FilePage sealed={sealed} /> : <PortalPage />}</I18nCore>
  </StrictMode>,
);
