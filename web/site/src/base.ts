// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Path from the current page to the site root, for pictures and video of the
// front page (its Polish version lives one directory down).
export const BASE_URL = typeof document === 'undefined' ? './' : document.documentElement.dataset.root ?? './';
