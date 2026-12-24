// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The articles: one Markdown file per language, <id>.en.md and <id>.pl.md in this
// directory, with a short header. A new pair of files is a new article; the list,
// the addresses, the feeds and the sitemap follow from it.
import type { Lang } from '../i18n';

export type PostText = { slug: string; title: string; description: string; body: string };
export type Post = { id: string; date: string; updated: string; figure: string } & Record<Lang, PostText>;

const HEAD = /^---\n([\s\S]*?)\n---\n/;
export function readPost(raw: string): Record<string, string> & { body: string } {
  const text = raw.replace(/\r\n/g, '\n');
  const head = HEAD.exec(text);
  if (!head) throw new Error('An article needs a header between two --- lines');
  const fields = Object.fromEntries(head[1]!.split('\n').filter((l) => !l.startsWith('#')).map((l) => [l.slice(0, l.indexOf(':')).trim(), l.slice(l.indexOf(':') + 1).trim()]));
  return { ...fields, body: text.slice(head[0].length) };
}

const files = import.meta.glob<string>('./*.md', { query: '?raw', import: 'default', eager: true });

function load(): Post[] {
  const ids = [...new Set(Object.keys(files).map((f) => /^\.\/(.+)\.(en|pl)\.md$/.exec(f)?.[1] ?? f))];
  return ids.map((id) => {
    const text = (lang: Lang) => {
      const raw = files[`./${id}.${lang}.md`];
      if (!raw) throw new Error(`Article ${id} has no ${lang} version`);
      return readPost(raw);
    };
    const [en, pl] = [text('en'), text('pl')];
    const pick = (t: ReturnType<typeof readPost>, lang: Lang): PostText => {
      for (const k of ['slug', 'title', 'description']) if (!t[k]) throw new Error(`Article ${id}.${lang}.md has no ${k}`);
      return { slug: t.slug!, title: t.title!, description: t.description!, body: t.body };
    };
    if (!/^\d{4}-\d{2}-\d{2}$/.test(en.date ?? '')) throw new Error(`Article ${id}.en.md has no date`);
    return { id, date: en.date!, updated: en.updated ?? en.date!, figure: en.figure ?? '', en: pick(en, 'en'), pl: pick(pl, 'pl') };
  }).sort((a, b) => b.date.localeCompare(a.date) || a.id.localeCompare(b.id));
}

export const posts: Post[] = load();
