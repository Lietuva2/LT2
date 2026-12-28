/*
 * Starts the turning logo (lt2-logo-spin.js) on the pages that have it (TurningLogo.razor), once the page has loaded and the
 * browser is idle, so it never holds up what the reader is doing. Until then, on a device without a mouse (a phone, a tablet)
 * and for a reader who prefers reduced motion, the still logo the server rendered inside the element stays, and the script is
 * not downloaded. The device decides, not the width, as in the menu (design 8.21).
 */
(function () {
  'use strict';

  const source = document.currentScript.dataset.spin;
  const turns = window.matchMedia('(hover: hover) and (prefers-reduced-motion: no-preference)');
  let asked = false;

  function whenIdle(work) {
    if ('requestIdleCallback' in window) window.requestIdleCallback(work);
    else window.setTimeout(work, 200);
  }

  function start() {
    if (asked || !turns.matches || !document.querySelector('lt2-logo-spin')) return;
    asked = true;
    whenIdle(() => {
      const script = document.createElement('script');
      script.src = source;
      document.head.append(script);
    });
  }

  if (document.readyState === 'complete') start();
  else window.addEventListener('load', start);
  // A page reached by Blazor's enhanced navigation is patched in, with no load event of its own.
  window.Blazor?.addEventListener?.('enhancedload', start);
  turns.addEventListener('change', start);
})();
