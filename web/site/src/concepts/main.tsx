// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Direction sketches for the owner to choose from (dev only, not in the build).
// Open /concepts.html?c=a, ?c=b or ?c=c.
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { ConceptA, ConceptB, ConceptC } from './Concepts';
import ConceptD from './ConceptD';
import './concepts.css';

const c = new URLSearchParams(location.search).get('c') ?? 'a';
const Page = c === 'd' ? ConceptD : c === 'b' ? ConceptB : c === 'c' ? ConceptC : ConceptA;
document.body.dataset.concept = c;

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <Page />
  </StrictMode>,
);
