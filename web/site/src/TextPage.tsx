// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { ArticlePage, BlogPage, FunctionsPage, LicensePage, MissingPage, PrivacyPage, TermsPage } from './components/pages';
import BuyPage from './components/BuyPage';
import ProductPage from './components/ProductPage';
import { posts } from './blog/posts';
import { usePage } from './page';

export default function TextPage() {
  const { page } = usePage();
  switch (page) {
    case 'blog': return <BlogPage />;
    case 'product': return <ProductPage />;
    case 'functions': return <FunctionsPage />;
    case 'license': return <LicensePage />;
    case 'privacy': return <PrivacyPage />;
    case 'buy': return <BuyPage />;
    case 'terms': return <TermsPage />;
  }
  const post = posts.find((p) => `post:${p.id}` === page);
  return post ? <ArticlePage post={post} /> : <MissingPage />;
}
