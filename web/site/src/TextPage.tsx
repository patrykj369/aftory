// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { ArticlePage, BlogPage, FunctionsPage, LicensePage, MissingPage, PrivacyPage } from './components/pages';
import { posts } from './blog/posts';
import { usePage } from './page';

export default function TextPage() {
  const { page } = usePage();
  switch (page) {
    case 'blog': return <BlogPage />;
    case 'functions': return <FunctionsPage />;
    case 'license': return <LicensePage />;
    case 'privacy': return <PrivacyPage />;
  }
  const post = posts.find((p) => `post:${p.id}` === page);
  return post ? <ArticlePage post={post} /> : <MissingPage />;
}
