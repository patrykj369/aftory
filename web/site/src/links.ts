// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Public links. Aftory is self-hosted; release packages are published on GitHub.
export const REPO_URL = 'https://github.com/patrykj369/aftory';
export const RELEASES_URL = `${REPO_URL}/releases`;
export const CHANGES_URL = `${REPO_URL}/commits/main`;
// The install guide that ships in the package as INSTALL.md (docs/49).
export const INSTALL_GUIDE_URL = `${REPO_URL}/blob/main/docs/49_SELF_HOSTED.md`;
// The agreements for companies (docs/79). The Polish text is the binding one.
export const LEGAL_URL = {
  en: { community: `${REPO_URL}/blob/main/legal/AFTORY_COMMUNITY.en.md`, agreement: `${REPO_URL}/blob/main/legal/COMMERCIAL_AGREEMENT.en.md` },
  pl: { community: `${REPO_URL}/blob/main/legal/AFTORY_COMMUNITY.md`, agreement: `${REPO_URL}/blob/main/legal/UMOWA_KOMERCYJNA.md` },
};
// Flip to true with the first published release: "Download" then points to the
// release list. Until then every install button leads to the install section,
// which says that the first package is being prepared.
export const HAS_RELEASE = false;
export const INSTALL_URL = HAS_RELEASE ? RELEASES_URL : '#install';
