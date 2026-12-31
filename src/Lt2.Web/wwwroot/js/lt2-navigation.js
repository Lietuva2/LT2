/*
 * Following a link shows that the next page is on its way, and the page goes to its top only once it has arrived (the
 * owner, 2026-11-28: "when I scroll down the list and select a bill, the page first scrolls to the top and then loads a
 * details page; if that takes a moment, it gives no clue the page is loading"). Blazor's enhanced navigation fetches the
 * next page and patches it in, but on a link to another page it scrolls to the top at the moment of the press, before
 * the request has even gone out, and shows nothing while it waits. This script, for every enhanced load (a link, a
 * form with data-enhance, Back and Forward):
 *   - shows the bar at the top of the screen (#nav-progress, App.razor) once the wait passes SHOW_DELAY, so a fast page
 *     shows nothing;
 *   - on a link to another page, puts the reader back where they stood at once, in the same event, before anything is
 *     painted, and goes to the top when Blazor says the page has been patched in (the link's fragment, if it has one, is
 *     Blazor's to scroll to). A link within the same page, a form and Back or Forward keep Blazor's own scrolling
 *     (lt2-return.js holds the place on Back and Forward);
 *   - a link inside data-keep-place (the views of "Projektai", ProjectViews.razor; owner, 2026-12-05) leads to another
 *     page as if it were the same one: the reader stays where they stood, as with the filters' form;
 *   - on a link whose fragment the patched page does not show yet, goes there when it does: a signed-in member's islands
 *     bring an argument or a comment further down the list, or open its discussion, only after the page is patched
 *     (design 8.33.7), when Blazor has already looked for it. A reader who scrolls or presses something meanwhile wins. So too
 *     when an island leads to another page itself (back from confirming one's identity, design 6.2), and when the page was loaded
 *     in full by a link that names such a part (an email's, or the end of taking over an MP's profile), not by Back or a reload;
 *   - on Back or Forward to the page still in the document, pressed before the next one has come, asks Blazor for that page
 *     again when its address has a fragment: Blazor takes the step for one within the page, does nothing, and the next
 *     page then came in under this one's address (owner, 2026-12-27);
 *   - in a window open since before a deploy, loads the page in full, once: a patched-in page never runs its script tags, so what
 *     that version brought would stand there dead (owner, 2026-12-29: "Dalintis has no effect" in the installed app, which stays
 *     open for days). Every form with data-enhance is a GET, so loading again sends nothing twice.
 * Nothing is stored. Without Blazor (no script, a full page load) nothing here runs.
 */
(function () {
  'use strict';

  if (!window.Blazor || typeof window.Blazor.addEventListener !== 'function') return;

  var SHOW_DELAY = 150;
  // A load that never reports its end (a failed request) does not leave the bar on for ever.
  var GIVE_UP = 20000;

  var showTimer = 0;
  var giveUpTimer = 0;
  // How long an island may take to show what the link leads to; longer on the visit's first page, where WebAssembly itself is fetched first.
  var ARRIVES = 5000;
  var FIRST_ARRIVES = 30000;

  var toTop = false;
  var toFragment = false;
  var stopWaiting = null;
  var press = null;

  function bar() {
    return document.getElementById('nav-progress');
  }

  function pageOf(href) {
    var url = new URL(href, document.baseURI);
    return url.origin + url.pathname + url.search;
  }

  // The page the reader is going to, and the one the document holds: apart only while a page is on its way.
  var shown = pageOf(window.location.href);
  var held = shown;

  function start() {
    shown = pageOf(window.location.href);
    window.clearTimeout(showTimer);
    window.clearTimeout(giveUpTimer);
    showTimer = window.setTimeout(function () {
      var el = bar();
      if (el) el.classList.add('nav-progress--on');
    }, SHOW_DELAY);
    giveUpTimer = window.setTimeout(stop, GIVE_UP);
  }

  function stop() {
    window.clearTimeout(showTimer);
    window.clearTimeout(giveUpTimer);
    var el = bar();
    if (el) el.classList.remove('nav-progress--on');
  }

  // As Blazor decides (NavigationEnhancement.ts): an element inside data-enhance-nav="false" is left to the browser.
  function enhancedLink(target) {
    if (!(target instanceof Element)) return null;
    var link = target.closest('a[href]');
    if (!link || link.hasAttribute('download') || (link.target && link.target !== '_self')) return null;
    var off = link.closest('[data-enhance-nav]');
    if (off && off.getAttribute('data-enhance-nav') === 'false') return null;
    return link;
  }

  // The part of the page the address names; a link's parameters may stand after it: until lt2-invitation.js has taken them, or as long as the visit (confirming one's identity).
  function part() {
    var name = window.location.hash.slice(1).split('&')[0];
    try {
      return decodeURIComponent(name);
    } catch (e) {
      return name; // not written as an address is: no part of a page has that name
    }
  }

  function place() {
    return pageOf(window.location.href) + '#' + part();
  }

  function fragment() {
    var el = document.getElementById(part());
    return el && el.getClientRects().length > 0 ? el : null;
  }

  function waitForFragment() {
    if (window.location.hash.length <= 1) return;
    var there = fragment();
    if (there) {
      there.scrollIntoView(); // Blazor may have looked for it a moment before the island had it
      return;
    }

    awaitFragment(ARRIVES, false);
  }

  // The page as it was loaded: the browser has been at the part if the page has it, so only one still to come is waited for.
  function waitOnArrival() {
    var entry = window.performance.getEntriesByType('navigation')[0];
    if (window.location.hash.length <= 1 || !entry || entry.type !== 'navigate' || window.scrollY > 1 || fragment()) return;
    awaitFragment(FIRST_ARRIVES, true);
  }

  // fromTop: the reader stands at the top until then; one who has moved in any way (the scrollbar too) is left where they are.
  function awaitFragment(time, fromTop) {
    var awaited = place();
    var observer = new MutationObserver(function () {
      var el = place() === awaited ? fragment() : null;
      if (!el && place() === awaited) return;
      stopWaiting();
      if (el && !(fromTop && window.scrollY > 1)) el.scrollIntoView();
    });
    var timer = window.setTimeout(function () { stopWaiting(); }, time);
    var acts = ['wheel', 'touchmove', 'keydown', 'pointerdown'];
    stopWaiting = function () {
      stopWaiting = null;
      observer.disconnect();
      window.clearTimeout(timer);
      acts.forEach(function (name) { window.removeEventListener(name, given, true); });
    };
    function given() {
      if (stopWaiting) stopWaiting();
    }
    acts.forEach(function (name) { window.addEventListener(name, given, { capture: true, passive: true }); });
    observer.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['open', 'hidden', 'id'] });
  }

  // Capture on the window runs before Blazor's listener on the document; the bubbling listener on the window runs after it.
  window.addEventListener('click', function () {
    press = { href: window.location.href, y: window.scrollY };
  }, true);

  window.addEventListener('click', function (event) {
    var before = press;
    press = null;
    if (!before || !event.defaultPrevented || window.location.href === before.href) return;
    var link = enhancedLink(event.target);
    if (!link || new URL(link.href, document.baseURI).href !== window.location.href) return;
    var from = new URL(before.href);
    var to = new URL(window.location.href);
    if (from.pathname === to.pathname && from.search === to.search) return; // a fragment on the same page
    start();
    toFragment = true;
    if (from.pathname !== to.pathname) {
      toTop = to.hash.length <= 1 && !link.closest('[data-keep-place]');
      if (Math.abs(window.scrollY - before.y) > 1) window.scrollTo(0, before.y);
    }
  });

  window.addEventListener('submit', function (event) {
    var form = event.target;
    if (!event.defaultPrevented || !(form instanceof HTMLFormElement) || !form.hasAttribute('data-enhance')) return;
    if (form.getAttribute('data-enhance') === 'false') return;
    toTop = false;
    toFragment = false;
    start();
  });

  window.addEventListener('popstate', function (event) {
    var to = pageOf(window.location.href);
    if (to === shown) return; // a fragment on the same page
    toTop = false;
    toFragment = false;
    start();
    // Blazor's own test for a step within the page (onPopState in NavigationEnhancement.ts): it left the pending load running.
    // Asking for the page ends that load.
    if (to === held && window.location.hash !== '' && event.state === null) {
      window.Blazor.navigateTo(window.location.href, { replaceHistoryEntry: true });
    }
  });

  // The scripts this window runs: those of the page it was opened with. A changed script has another address (its fingerprint).
  var ran = null;

  function pageScripts() {
    return Array.from(document.querySelectorAll('body script[src]'), function (script) { return script.src; });
  }

  document.addEventListener('DOMContentLoaded', function () {
    ran = new Set(pageScripts());
    waitOnArrival();
  });

  function fromAnotherVersion() {
    return ran !== null && pageScripts().some(function (src) { return !ran.has(src); });
  }

  window.Blazor.addEventListener('enhancedload', function () {
    // Not under a feedback being written, nor while a typed text would go with it (lt2-unsaved.js): a later page then does it.
    if (fromAnotherVersion() && !document.querySelector('details.feedback[open]') && !(window.lt2Unsaved && window.lt2Unsaved.pending())) {
      window.location.reload();
      return;
    }
    // An island led here itself (NavigateTo), with no press that said so: to the fragment, as from a link.
    if (shown !== pageOf(window.location.href)) toFragment = true;
    shown = pageOf(window.location.href);
    held = shown;
    stop();
    if (toTop) {
      toTop = false;
      window.scrollTo(0, 0);
    }
    if (stopWaiting) stopWaiting();
    if (toFragment) {
      toFragment = false;
      waitForFragment();
    }
  });
})();
