// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Public links. Aftory is self-hosted; release packages are published on GitHub.
export const REPO_URL = 'https://github.com/patrykj369/aftory';
export const RELEASES_URL = `${REPO_URL}/releases`;
export const CHANGES_URL = `${REPO_URL}/blob/main/CHANGELOG.md`;
// The install guide that ships in the package.
export const INSTALL_GUIDE_URL = { en: `${REPO_URL}/blob/main/deploy/guide/INSTALL.md`, pl: `${REPO_URL}/blob/main/deploy/guide/INSTALL.pl.md` };
// How to report a vulnerability in Aftory, one file with both languages.
export const SECURITY_URL = { en: `${REPO_URL}/blob/main/SECURITY.md`, pl: `${REPO_URL}/blob/main/SECURITY.md#polityka-bezpieczeństwa` };
// The agreements for companies (docs/79). The Polish text is the binding one.
export const AGREEMENTS_URL = `${REPO_URL}/tree/main/legal`;
export const LEGAL_URL = {
  en: { community: `${REPO_URL}/blob/main/legal/AFTORY_COMMUNITY.en.md`, agreement: `${REPO_URL}/blob/main/legal/COMMERCIAL_AGREEMENT.en.md` },
  pl: { community: `${REPO_URL}/blob/main/legal/AFTORY_COMMUNITY.md`, agreement: `${REPO_URL}/blob/main/legal/UMOWA_KOMERCYJNA.md` },
};
// Flip to true with the first published release: "Download" then points to the
// release list. Until then every install button leads to the install section,
// which says that the first package is being prepared.
export const HAS_RELEASE = false;
export const INSTALL_URL = HAS_RELEASE ? RELEASES_URL : '#install';
export const CONTACT_EMAIL = 'contact@patrykjablonski.cloud';
