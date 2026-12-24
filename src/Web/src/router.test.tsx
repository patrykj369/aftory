// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Addresses after the # (PSCP-127): the browser demo has no server that could answer an address of its own.
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';

afterEach(() => {
  cleanup();
  vi.resetModules();
  window.history.replaceState(null, '', '/');
});

async function start(hash: boolean) {
  const router = await import('./router');
  if (hash) router.keepAddressInHash();
  function Where() {
    return (
      <>
        <output>{`${router.usePath()} ${router.useSearchParam('sort') ?? '-'}`}</output>
        <router.Link href="/campaigns?sort=priority">go</router.Link>
      </>
    );
  }
  render(<Where />);
  return router;
}

it('keeps the address in the path by default', async () => {
  await start(false);
  fireEvent.click(screen.getByText('go'));
  expect(window.location.pathname + window.location.search).toBe('/campaigns?sort=priority');
  expect(screen.getByRole('status').textContent).toBe('/campaigns priority');
});

it('keeps it after the # when asked, and a link inside the page changes no screen', async () => {
  window.history.replaceState(null, '', '/demo/?lang=pl#/products');
  const router = await start(true);
  expect(screen.getByRole('status').textContent).toBe('/products -');
  expect(screen.getByText('go').getAttribute('href')).toBe('#/campaigns?sort=priority');
  fireEvent.click(screen.getByText('go'));
  expect(window.location.pathname + window.location.search + window.location.hash).toBe('/demo/?lang=pl#/campaigns?sort=priority');
  expect(router.currentSearch()).toBe('?sort=priority');
  act(() => {
    window.history.pushState(null, '', '#main');
    window.dispatchEvent(new PopStateEvent('popstate'));
  });
  expect(screen.getByRole('status').textContent).toBe('/campaigns priority');
});
