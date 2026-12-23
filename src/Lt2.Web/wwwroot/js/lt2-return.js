/*
 * Back and Forward keep the reader's place (the owner, 2026-11-17: "following a link from the bill's page and pressing Back
 * sometimes lands scrolled to the bottom"). Blazor's enhanced navigation does not load the page again on Back: it fetches it
 * and patches the page that is there (the one just left) into it. The browser restores the scroll position at once, on the
 * old content, and while the patch moves nodes around, the browser's scroll anchoring follows whichever node it had picked,
 * which may end up far down the bill's page. This keeps, per visit (the browser's own key of the history entry: a page opened again
 * later by a link is another visit; per address in a browser without it), where the reader last stood (in memory only: nothing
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
 * reader scrolls, also when the island that holds it starts meanwhile and brings it anew (owner, 2026-12-23). While the link is not there, the nearest element with an id around it that is (in the same place of the
 * page) is kept where it stood instead, and the link takes over when it comes: a link the reader took away on the page it
 * led to (owner, 2026-12-03: a bill unfollowed on its page is gone from "Jūsų projektai" on Back, and the page landed on
 * the agenda below it, since the distance was held while the panel had not filled in and the panel then grew above it)
 * leaves its list where it stood, with the next row in its place. When nothing around it comes, the distance stays.
 * Until the page Back went to has come, the page that is there stays where it stands (the owner, 2026-12-15: Back from a
 * bill to a long list showed the bill's page at its bottom for a moment, since the list's place lay beyond the end of the
 * shorter bill page): the browser's own restoring is turned off for the entries Blazor's navigation makes, and the list's
 * place is taken only once Blazor has patched the list in, before it is painted.
 * An address this page has no place for (it was read before the page was loaded again: the owner, 2026-11-30, "if I
 * reload details page, it goes back to the bottom of the list on back. Should probably better stay on top?") opens at
 * its top, held there in the same way. The browser's own place from its history comes too late to use: it is not
 * there yet when Back is pressed, and lands wherever the patch has moved things by then. A change of the fragment alone
 * is left to the browser.
 * Without Blazor (no script, a full page load) the browser's own restoring is untouched.
 */
(function () {
  'use strict';

  // The visit the browser is at: its history entry.
  function visitNow() {
    var entry = window.navigation && window.navigation.currentEntry;
    return entry ? entry.key : window.location.href;
  }

  // Per visit, where the reader last stood.
  var places = new Map();
  // How long after the page has loaded the followed link is kept in its place while islands fill in.
  var KEEP = 3000;

  // Per visit, the link the reader followed from it: its href as written, the ids of the elements around it (nearest
  // first), which of the links with both it was, where it stood on the screen, and where each element around it stood.
  var followed = new Map();
  var holding = null;
  // The followed link of the page Back went to, looked for once the page has loaded and until KEEP has passed.
  var anchor = null;
  // The followed link found again (or, until it is, the nearest element around it that is), kept where it stood until KEEP
  // has passed or the reader scrolls. level: 0 for the link, k for the k-th element around it.
  var keeping = null;
  // The safety timer of the hold under way: cleared when the page reports its load or another Back starts a hold.
  var holdTimer = 0;
  // The link pressed, measured before Blazor changes the address; recorded as followed only if the press left the page.
  var press = null;
  // The place of the page Back went to, taken once Blazor has patched that page in; until then the page that is there is
  // held where it stood.
  var pending = null;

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
      // An island that starts replaces the markup the link was found in: looked for again in what it brought.
      var lost = keeping.link.isConnected ? null : keeping.anchor;
      keeping = null;
      if (lost && anchor === null) {
        anchor = lost;
        toAnchor();
      }
      return;
    }
    var delta = keeping.link.getBoundingClientRect().top - keeping.top;
    if (Math.abs(delta) > 1) window.scrollBy(0, delta);
  }

  // The nearest element around the followed link that the page has, in the same place (the same ids around it).
  function around(anchor) {
    var ids = anchor.parts ? anchor.parts.split(' ') : [];
    for (var i = 0; i < ids.length; i++) {
      var el = document.getElementById(ids[i]);
      if (el && partsOf(el) === ids.slice(i + 1).join(' ')) return { el: el, level: i + 1, top: anchor.around[i] };
    }
    return null;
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
    if (link) {
      keeping = { link: link, top: anchor.top, until: anchor.until, level: 0, anchor: anchor };
      anchor = null;
    } else {
      // Still looked for: an island may bring the link later.
      var near = around(anchor);
      if (near && (keeping === null || !keeping.link.isConnected || near.level <= keeping.level)) {
        keeping = { link: near.el, top: near.top, until: anchor.until, level: near.level };
      }
    }
    keep();
  }

  function remember() {
    // The address is already the one Back went to, the page is not: its scrolling is no place of that address.
    if (holding === null && pending !== null) return;
    if (holding === null) places.set(visitNow(), window.scrollY);
    else hold();
  }

  function hold() {
    if (holding === null) {
      if (pending !== null) return;
      toAnchor();
      keep();
      return;
    }
    if (Math.abs(window.scrollY - holding) > 1) window.scrollTo(0, holding);
  }

  // The page Back went to has come: its place is held from now on.
  function arrived() {
    if (pending === null) return;
    holding = pending;
    pending = null;
    hold();
  }

  function release() {
    window.clearTimeout(holdTimer);
    holdTimer = 0;
    arrived();
    if (holding === null) return;
    hold();
    holding = null;
    if (anchor !== null) anchor.until = performance.now() + KEEP;
    toAnchor();
    document.documentElement.style.removeProperty('overflow-anchor');
    remember();
  }

  // The page Back went to has not come in time. The page that is there is let go where it stands, and the place still waits: a
  // slow page that comes later is put there, unless the reader has scrolled or pressed something by then.
  function letGo() {
    if (pending === null) {
      release();
      return;
    }
    holding = null;
    document.documentElement.style.removeProperty('overflow-anchor');
  }

  window.addEventListener('scroll', remember, { passive: true });

  // Capture on the window: measured before Blazor's listener on the document changes the address.
  window.addEventListener('click', function (event) {
    press = null;
    var link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    // A link that opens elsewhere (a new tab, a download) leaves the page where it is.
    if (!link || link.hasAttribute('download') || (link.target && link.target !== '_self')) return;
    var href = link.getAttribute('href');
    var parts = partsOf(link);
    var tops = [];
    for (var el = link.parentElement; el && el !== document.body && el !== document.documentElement; el = el.parentElement) {
      if (el.id) tops.push(el.getBoundingClientRect().top);
    }
    press = {
      from: window.location.href,
      visit: visitNow(),
      link: { href: href, parts: parts, nth: linksTo(href, parts).indexOf(link), top: link.getBoundingClientRect().top, around: tops }
    };
  }, true);

  // Bubbling on the window, after Blazor's listener (as lt2-navigation.js decides): only a plain primary press that leaves
  // the page is a followed link. A press with a modifier (a new tab or window) leaves the page where it is; a link whose
  // default something else prevented, with the address unchanged (an island's "Rodyti daugiau"), went nowhere. Blazor's
  // enhanced navigation prevents the default itself, and has changed the address by now.
  window.addEventListener('click', function (event) {
    var pressed = press;
    press = null;
    if (!pressed || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    if (event.defaultPrevented && window.location.href === pressed.from) return;
    followed.set(pressed.visit, pressed.link);
  });

  function pageOf(href) {
    var url = new URL(href, document.baseURI);
    return url.origin + url.pathname + url.search;
  }

  var shown = pageOf(window.location.href);

  window.addEventListener('popstate', function () {
    var visit = visitNow();
    var place = places.get(visit);
    keeping = null;
    anchor = followed.get(visit) || null;
    followed.delete(visit);
    var page = pageOf(window.location.href);
    var samePage = page === shown;
    shown = page;
    if (place === undefined) {
      anchor = null;
      if (samePage) return; // a fragment on the same page
      place = 0;
    }
    // The page that is there stays where it stands until the one Back went to has come (enhancedload); on the same page
    // (a fragment) nothing is to come.
    pending = samePage ? null : place;
    holding = samePage ? place : window.scrollY;
    document.documentElement.style.setProperty('overflow-anchor', 'none');
    hold();
    // A patch that never reports its end (a failed request, a full load) does not hold the page for ever. One timer per hold:
    // the timer of an earlier Back must not end this one early.
    window.clearTimeout(holdTimer);
    holdTimer = window.setTimeout(letGo, 4000);
  });

  // The reader's own scrolling ends the hold at once.
  ['wheel', 'touchstart', 'keydown', 'pointerdown'].forEach(function (name) {
    window.addEventListener(name, function () {
      keeping = null;
      anchor = null;
      pending = null;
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
    // The browser's own restoring would scroll the page that is there to the place of the one Back goes to, before it has come.
    // It is turned off for the entries Blazor's navigation leaves and makes (set on the entry left just before Blazor adds the
    // next, which takes it over), not at load: a page loaded afresh (a reload, Back from another site) is still restored by the
    // browser, and so is the entry the document is left from.
    if ('scrollRestoration' in window.history) {
      var pushState = window.history.pushState;
      window.history.pushState = function () {
        window.history.scrollRestoration = 'manual';
        return pushState.apply(window.history, arguments);
      };
      window.addEventListener('pagehide', function () { window.history.scrollRestoration = 'auto'; });
    }
    window.Blazor.addEventListener('enhancedload', function () {
      shown = pageOf(window.location.href);
      // At once, in the task that patched the page in, so it is first painted at its place.
      arrived();
      // One frame more for the layout the patch left.
      window.requestAnimationFrame(release);
    });
  }
})();
