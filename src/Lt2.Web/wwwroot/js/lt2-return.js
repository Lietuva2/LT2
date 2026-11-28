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
 * one with the same address, the same one of them when the page has several; when it is gone, the distance stays.
 * Without Blazor (no script, a full page load) the browser's own restoring is untouched.
 */
(function () {
  'use strict';

  var places = new Map();
  // Per address, the link the reader followed from it: its href as written, which of the links with it, and where it stood.
  var followed = new Map();
  var holding = null;
  var anchor = null;

  function linksTo(href) {
    return Array.prototype.filter.call(document.querySelectorAll('a[href]'), function (a) {
      return a.getAttribute('href') === href;
    });
  }

  // Back to the followed link's place on the screen, if the page still has it.
  function toAnchor() {
    if (anchor === null) return;
    var links = linksTo(anchor.href);
    var link = links[anchor.nth] || links[0];
    var top = anchor.top;
    anchor = null;
    if (!link) return;
    var delta = link.getBoundingClientRect().top - top;
    if (Math.abs(delta) > 1) window.scrollBy(0, delta);
  }

  function remember() {
    if (holding === null) places.set(window.location.href, window.scrollY);
    else hold();
  }

  function hold() {
    if (holding === null) return;
    if (Math.abs(window.scrollY - holding) > 1) window.scrollTo(0, holding);
  }

  function release() {
    if (holding === null) return;
    hold();
    holding = null;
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
    followed.set(window.location.href, { href: href, nth: linksTo(href).indexOf(link), top: link.getBoundingClientRect().top });
  }, true);

  window.addEventListener('popstate', function () {
    var place = places.get(window.location.href);
    anchor = followed.get(window.location.href) || null;
    followed.delete(window.location.href);
    if (place === undefined) {
      anchor = null;
      return;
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
      if (holding === null) return;
      holding = null;
      anchor = null;
      document.documentElement.style.removeProperty('overflow-anchor');
    }, { passive: true, capture: true });
  });

  new MutationObserver(hold).observe(document.documentElement, { childList: true, subtree: true });

  // Loaded after blazor.web.js (App.razor), as lt2-theme-blazor.js is.
  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    window.Blazor.addEventListener('enhancedload', function () {
      // One frame more for the layout the patch left.
      window.requestAnimationFrame(release);
    });
  }
})();
