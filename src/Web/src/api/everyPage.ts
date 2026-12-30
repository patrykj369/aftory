// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Page } from './products';

/** The largest page the lists of the registry give. */
export const largestPage = 200;

/**
 * Every record of a list that comes in pages. A list to choose from needs them all: one that ends after the first page
 * hides records and says nothing about it (PSCP-173).
 */
export async function everyPage<T>(load: (cursor: string | null) => Promise<Page<T>>): Promise<T[]> {
  const items: T[] = [];
  let cursor: string | null = null;
  do {
    const page: Page<T> = await load(cursor);
    items.push(...page.items);
    const next: string | null = page.page?.nextCursor ?? null;
    if (next === cursor) break;
    cursor = next;
  } while (cursor !== null);
  return items;
}
