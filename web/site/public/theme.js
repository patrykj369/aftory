// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Runs before the first paint (a plain script in <head>), so that the page never flashes in the other theme:
// the visitor's choice if there is one, otherwise what the system asks for. The switch is src/theme.ts.
(function () {
  var theme = null;
  try {
    theme = window.localStorage.getItem('aftory.theme');
  } catch (e) {
    // storage blocked: the page follows the system
  }
  if (theme !== 'light' && theme !== 'dark') theme = window.matchMedia('(prefers-color-scheme: light)').matches ? 'light' : 'dark';
  document.documentElement.setAttribute('data-theme', theme);
})();
