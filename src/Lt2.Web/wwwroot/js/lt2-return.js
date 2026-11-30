/*
 * Back and Forward keep the reader's place (the owner, 2026-11-17: "following a link from the bill's page and pressing Back
 * sometimes lands scrolled to the bottom"). Blazor's enhanced navigation does not load the page again on Back: it fetches it
 * and patches the page that is there (the one just left) into it. The browser restores the scroll position at once, on the
 * old content, and while the patch moves nodes around, the browser's scroll anchoring follows whichever node it had picked,
 * which may end up far down the bill's page. This keeps, per address, where the reader last stood (in memory only: nothing
 * is stored in the browser, design 8.22.1), and on Back or Forward holds that place while the page is patched: scroll
 * anchoring off, and back to the place whenever anything moves it. Once Blazor says the page has loaded it goes there once
 * more and gives scroll anchoring back, so islands that grow afterwards keep the reader's place as usual. A person who
 * scrolls meanwhile wins.
 * A page that went back to a link the reader followed puts that link where it stood on the screen, not only the same
 * distance from the top (the owner, 2026-11-28: after a side taken on a bill's page, Back to the list kept the distance
 * but the bill had moved up the list, which is ordered by activity, so the reader was somewhere else). The link is the
 * one with the same address in the same place of the page: the same chain of elements with an id around it (a day of
 * the agenda, a row of "Jūsų projektai"), the same one of them when there are several. Islands fill in after the page has
 * loaded (the panel reads the member's bills, design 8.7): a link in one that has not filled in yet is waited for, not
 * taken from elsewhere on the page (owner, 2026-11-30: a bill opened from "Jūsų projektai" came back as its row in the
 * agenda), and for a few seconds the link is kept in its place whenever the page changes, since islands above it grow
 * the page (owner, 2026-11-29: Back from the first day's last bill landed at the end of the second day), until the
 * reader scrolls. When the link does not come, the distance stays.
 * An address this page has no place for (it was read before the page was loaded again: the owner, 2026-11-30, "if I
 * reload details page, it goes back to the bottom of the list on back. Should probably better stay on top?") opens at
 * its top, held there in the same way. The browser's own place from its history comes too late to use: it is not
 * there yet when Back is pressed, and lands wherever the patch has moved things by then. A change of the fragment alone
 * is left to the browser.
 * Without Blazor (no script, a full page load) the browser's own restoring is untouched.
 */
(function () {
  'use strict';

  var places = new Map();
  // How long after the page has loaded the followed link is kept in its place while islands fill in.
  var KEEP = 3000;

  // Per address, the link the reader followed from it: its href as written, the ids of the elements around it (nearest
  // first), which of the links with both it was, and where it stood on the screen.
  var followed = new Map();
  var holding = null;
  // The followed link of the page Back went to, looked for once the page has loaded and until KEEP has passed.
  var anchor = null;
  // The followed link found again, kept where it stood until KEEP has passed or the reader scrolls.
  var keeping = null;

  function partsOf(link) {
    var parts = [];
    for (var el = link.parentElement; el && el !== document.body && el !== document.documentElement; el = el.parentElement) {
      if (el.id) parts.push(el.id);
    }
    return parts.join(' ');
  }

  // The links with the href in the same place of the page, in the page's order.
  function linksTo(href, parts) {
    return Array.prototype.filter.call(document.querySelectorAll('a[href]'), function (a) {
      return a.getAttribute('href') === href && partsOf(a) === parts;
    });
  }

  function keep() {
    if (keeping === null) return;
    if (!keeping.link.isConnected || performance.now() > keeping.until) {
      keeping = null;
      return;
    }
    var delta = keeping.link.getBoundingClientRect().top - keeping.top;
    if (Math.abs(delta) > 1) window.scrollBy(0, delta);
  }

  // Back to the followed link's place on the screen once the page has it (an island may bring it later), and kept there
  // for a while.
  function toAnchor() {
    if (anchor === null) return;
    if (performance.now() > anchor.until) {
      anchor = null;
      return;
    }
    var links = linksTo(anchor.href, anchor.parts);
    var link = links[anchor.nth] || links[0];
    if (!link) return;
    keeping = { link: link, top: anchor.top, until: anchor.until };
    anchor = null;
    keep();
  }

  function remember() {
    if (holding === null) places.set(window.location.href, window.scrollY);
    else hold();
  }

  function hold() {
    if (holding === null) {
      toAnchor();
      keep();
      return;
    }
    if (Math.abs(window.scrollY - holding) > 1) window.scrollTo(0, holding);
  }

  function release() {
    if (holding === null) return;
    hold();
    holding = null;
    if (anchor !== null) anchor.until = performance.now() + KEEP;
    toAnchor();
    document.documentElement.style.removeProperty('overflow-anchor');
    remember();
  }

  window.addEventListener('scroll', remember, { passive: true });

  // Capture: before Blazor's listener changes the address.
  window.addEventListener('click', function (event) {
    var link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link) return;
    var href = link.getAttribute('href');
    var parts = partsOf(link);
    followed.set(window.location.href, { href: href, parts: parts, nth: linksTo(href, parts).indexOf(link), top: link.getBoundingClientRect().top });
  }, true);

  function pageOf(href) {
    var url = new URL(href, document.baseURI);
    return url.origin + url.pathname + url.search;
  }

  var shown = pageOf(window.location.href);

  window.addEventListener('popstate', function () {
    var place = places.get(window.location.href);
    keeping = null;
    anchor = followed.get(window.location.href) || null;
    followed.delete(window.location.href);
    var page = pageOf(window.location.href);
    var samePage = page === shown;
    shown = page;
    if (place === undefined) {
      anchor = null;
      if (samePage) return; // a fragment on the same page
      place = 0;
    }
    holding = place;
    document.documentElement.style.setProperty('overflow-anchor', 'none');
    hold();
    // A patch that never reports its end (a failed request, a full load) does not hold the page for ever.
    window.setTimeout(release, 4000);
  });

  // The reader's own scrolling ends the hold at once.
  ['wheel', 'touchstart', 'keydown', 'pointerdown'].forEach(function (name) {
    window.addEventListener(name, function () {
      keeping = null;
      anchor = null;
      if (holding === null) return;
      holding = null;
      document.documentElement.style.removeProperty('overflow-anchor');
    }, { passive: true, capture: true });
  });

  new MutationObserver(hold).observe(document.documentElement, { childList: true, subtree: true, characterData: true });
  // A part that grows without new nodes (an image, a font) moves the kept link too.
  if (typeof ResizeObserver === 'function') new ResizeObserver(keep).observe(document.body);

  // Loaded after blazor.web.js (App.razor), as lt2-theme-blazor.js is.
  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    window.Blazor.addEventListener('enhancedload', function () {
      shown = pageOf(window.location.href);
      // One frame more for the layout the patch left.
      window.requestAnimationFrame(release);
    });
  }
})();
