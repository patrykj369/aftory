// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Minimal client-side routing: a handful of screens does not justify a router dependency.
import { useEffect, useState, type AnchorHTMLAttributes, type MouseEvent } from 'react';

const listeners = new Set<() => void>();

let inHash = false;
let hashAddress = '/';

/**
 * Keeps the address of a screen after the # (#/campaigns?sort=priority): the browser demo (PSCP-127) is one file on a
 * static website, so no server can answer an address of its own. Called once, before the first render.
 */
export function keepAddressInHash() {
  inHash = true;
}

/** Where the application is, whichever part of the address holds it. */
function here(): { pathname: string; search: string } {
  if (!inHash) return window.location;
  // A link inside the page (#main) is not an address of a screen: the screen stays as it was.
  if (window.location.hash.startsWith('#/')) hashAddress = window.location.hash.slice(1);
  const [pathname = '/', search] = hashAddress.split('?', 2);
  return { pathname, search: search ? `?${search}` : '' };
}

const hrefOf = (to: string) => (inHash && to.startsWith('/') ? `#${to}` : to);

/** The query string of the current screen, with its "?"; empty when there is none. */
export const currentSearch = () => here().search;

export function navigate(to: string, { replace = false } = {}) {
  if (replace) window.history.replaceState(null, '', hrefOf(to));
  else window.history.pushState(null, '', hrefOf(to));
  listeners.forEach((l) => l());
}

export function usePath(): string {
  const [path, setPath] = useState(() => here().pathname);
  useEffect(() => {
    const update = () => setPath(here().pathname);
    listeners.add(update);
    window.addEventListener('popstate', update);
    return () => {
      listeners.delete(update);
      window.removeEventListener('popstate', update);
    };
  }, []);
  return path;
}

/** One value from the query string, followed as navigation changes it; null when it is not there. */
export function useSearchParam(name: string): string | null {
  const read = () => new URLSearchParams(currentSearch()).get(name);
  const [value, setValue] = useState(read);
  useEffect(() => {
    const update = () => setValue(new URLSearchParams(currentSearch()).get(name));
    listeners.add(update);
    window.addEventListener('popstate', update);
    return () => {
      listeners.delete(update);
      window.removeEventListener('popstate', update);
    };
  }, [name]);
  return value;
}

export function Link({ href, onClick, ...rest }: AnchorHTMLAttributes<HTMLAnchorElement> & { href: string }) {
  const handle = (e: MouseEvent<HTMLAnchorElement>) => {
    onClick?.(e);
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    navigate(href);
  };
  return <a href={hrefOf(href)} onClick={handle} {...rest} />;
}
