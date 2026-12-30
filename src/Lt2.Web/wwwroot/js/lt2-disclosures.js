/*
 * Design 8.15: a re-render must not close what the person opened. A <details class="more"> (and an action row's "Komentarai",
 * <details class="discuss">, design 8.16.1, and the bill page's proposals, <details class="props">, 8.33.1) works without script, so a
 * person may open one on the prerendered page before its island has started; when WebAssembly starts, Blazor replaces the
 * prerendered markup and the new <details> comes up closed. This remembers which disclosures the person opened or closed
 * (by id, or by position among the page's disclosures when one has no id) and gives the replacement the same state.
 * It never opens anything the person did not open, and does nothing on a page without disclosures. A page reached by a link
 * starts with nothing remembered. Back and Forward give a page the disclosures it had open when it was left (owner, 2026-12-23:
 * the bill's proposals were closed again after Back, with the page in another place), once Blazor has patched it in and before
 * it is painted, so the place lt2-return.js puts the reader at is the one they left. Only those with an id: a position
 * may be another disclosure's by then. Kept per visit, not per address: a bill opened again later by a link is another visit, and
 * what is open there says nothing of the first (the browser's own key of the history entry, which stays when an island replaces the
 * address; a browser without it keeps the last visit's per path). What the page being left has open is not taken for the page that comes (owner,
 * 2026-11-17). In memory only: a page loaded again starts closed.
 * One thing a link opens: a section's <details data-opened-by-link> (the speeches on a vote's page, 8.29.3), when the link leads to
 * that section. Who pressed "Kas pasakyta posėdyje" has asked for it.
 */
(function () {
  'use strict';

  // The visit the browser is at: its history entry.
  function visitNow() {
    var entry = window.navigation && window.navigation.currentEntry;
    return entry ? entry.key : window.location.pathname;
  }

  var opened = new Set();
  // Those that were closed when the visit Back or Forward went to was left, until the person opens them: when the page between
  // had not come yet, Blazor keeps the island of the other visit to the same page as it stands.
  var shut = new Set();
  // Per visit, whether each disclosure with an id was open when the page was left.
  var left = new Map();
  var page = window.location.pathname;
  var visit = visitNow();
  // The address is the next page's already, the document still the last one's: nothing that happens in it counts.
  var arriving = false;
  // Back and Forward give the page as it was left; a link followed opens what it leads to.
  var back = false;
  var SELECTOR = 'details.more, details.discuss, details.props';

  function all() {
    return document.querySelectorAll(SELECTOR);
  }

  // Blazor went to another page: what the one left had open is put away, and nothing of it counts.
  function leave() {
    if (!arriving) {
      left.set(visit, Array.prototype.filter.call(all(), function (details) { return details.id; })
        .map(function (details) { return { key: keyOf(details), open: details.open }; }));
    }
    page = window.location.pathname;
    visit = visitNow();
    opened.clear();
    shut.clear();
    arriving = true;
  }

  // The same page came again with another filter or more rows: the patch closes what the person opened, as the served page has it
  // closed. Only those with an id: a position may be another row's now.
  function keepOpened() {
    opened.forEach(function (key) {
      var details = key.indexOf('id:') === 0 ? document.getElementById(key.slice(3)) : null;
      if (details && details.matches(SELECTOR)) details.open = true;
    });
  }

  function reopen() {
    if (opened.size === 0 && shut.size === 0) return;
    var list = all();
    for (var i = 0; i < list.length; i++) {
      var key = keyOf(list[i]);
      if (!list[i].open && opened.has(key)) list[i].open = true;
      else if (list[i].open && shut.has(key)) list[i].open = false;
    }
  }

  function keyOf(details) {
    if (details.id) return 'id:' + details.id;
    return 'at:' + Array.prototype.indexOf.call(all(), details);
  }

  function openTarget(hash) {
    if (hash.length <= 1) return;
    var target = document.getElementById(hash.slice(1));
    var details = target && target.querySelector(':scope > details[data-opened-by-link]');
    if (details) details.open = true;
  }

  // Within the page, before the browser or Blazor looks for the place: also when the address names it already.
  document.addEventListener('click', function (event) {
    var link = event.target instanceof Element ? event.target.closest('a[href*="#"]') : null;
    if (link && link.pathname === window.location.pathname && link.origin === window.location.origin) openTarget(link.hash);
  }, true);
  openTarget(window.location.hash);

  // "toggle" does not bubble: listen while it travels down.
  document.addEventListener('toggle', function (event) {
    var details = event.target;
    if (!(details instanceof HTMLDetailsElement) || !details.matches(SELECTOR)) return;
    if (arriving) return;
    if (details.open) {
      opened.add(keyOf(details));
      shut.delete(keyOf(details));
    } else {
      opened.delete(keyOf(details));
    }
  }, true);

  window.addEventListener('popstate', function () {
    // On the same page (a fragment, another filter) what is open stays, unless this is an earlier visit to it.
    var to = visitNow();
    if (window.location.pathname === page && (to === visit || !left.has(to))) {
      visit = to;
      return;
    }
    leave();
    back = true;
    (left.get(visit) || []).forEach(function (was) { (was.open ? opened : shut).add(was.key); });
  });

  function hasDisclosure(node) {
    return node.nodeType === 1 && (node.matches(SELECTOR) || node.querySelector(SELECTOR) !== null);
  }

  // A disclosure taken out of the page while open counts as opened, whether or not its "toggle" was seen: the event is
  // queued, and when the island starts in that instant it fires on an element that is no longer in the document. Only
  // one with an id can be recognised once it is out of the page.
  function rememberRemoved(node) {
    if (node.nodeType !== 1) return;
    var list = node.matches(SELECTOR) ? [node] : node.querySelectorAll(SELECTOR);
    for (var i = 0; i < list.length; i++) {
      if (list[i].open && list[i].id && !shut.has('id:' + list[i].id)) opened.add('id:' + list[i].id);
    }
  }

  var observer = new MutationObserver(function (records) {
    if (arriving) return;
    var added = false;
    for (var i = 0; i < records.length; i++) {
      for (var r = 0; r < records[i].removedNodes.length; r++) {
        rememberRemoved(records[i].removedNodes[r]);
      }
      for (var j = 0; j < records[i].addedNodes.length && !added; j++) {
        if (hasDisclosure(records[i].addedNodes[j])) added = true;
      }
    }
    if (added) reopen();
  });
  observer.observe(document.documentElement, { childList: true, subtree: true });

  // The next page is patched in: its changes so far are the patch's, not the person's. Loaded after blazor.web.js and before
  // lt2-return.js (App.razor), so what is reopened stands when the reader's place is taken.
  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    // A link followed. An address an island only replaces (a tab of "Moderavimas") stays the same document's.
    var pushState = window.history.pushState;
    window.history.pushState = function () {
      var result = pushState.apply(window.history, arguments);
      if (window.location.pathname === page) visit = visitNow();
      else {
        leave();
        back = false;
      }
      return result;
    };
    window.Blazor.addEventListener('enhancedload', function () {
      page = window.location.pathname; // a redirect, or an island replaced it
      visit = visitNow();
      if (!arriving) {
        keepOpened();
        return;
      }
      observer.takeRecords();
      arriving = false;
      left.delete(visit); // kept until now: the reader may go on before the page they went back to has come
      reopen();
      if (!back) openTarget(window.location.hash);
    });
  }
})();
