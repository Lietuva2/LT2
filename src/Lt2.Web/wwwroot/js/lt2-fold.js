/*
 * Design 8.35.3: a bill's entry in "Veikla" (component Components/Activity/ActivityFeed.razor) after a comment in it was deleted or hidden from
 * another row (CommentBubble.razor writes .feed__gone, and lt2.css takes the row away). "Dar 2 įvykiai · 1 neskaitytas" then counts what still
 * stands folded, and the next one comes out of the fold, so the newest three stay open. A comment that is back is counted again where it stands.
 * Rows are moved, never drawn anew, so what is half written in one stays. Until something is gone, the server's page stands as it is, and it
 * does without this script: the page opened again counts right.
 */
(function () {
  'use strict';

  var FIRST = 3; // as ActivityFeed.razor
  var watched = new WeakSet();
  var changed = new WeakSet(); // the entries something was gone from
  var due = false;

  // As lt2.css: gone, unless something is half written in the row.
  function stands(row) {
    return !row.querySelector('.feed__gone') || !!row.querySelector('.feed__held');
  }

  function form(from, name, count) {
    var rule = new Intl.PluralRules('lt').select(count);
    return from.getAttribute('data-' + name + '-' + (rule === 'one' || rule === 'few' ? rule : 'many')).replace('{0}', String(count));
  }

  // Moved without a blink where the browser can; else not while the person is in it, and it comes out with the next change.
  function move(row, list) {
    if (list.moveBefore) {
      list.moveBefore(row, null);
      return true;
    }
    if (row.contains(document.activeElement)) return false;
    list.appendChild(row);
    return true;
  }

  function settle(entry) {
    var fold = entry.querySelector('.feed__older');
    if (!fold || !(changed.has(entry) || entry.querySelector('.feed__gone'))) return;
    changed.add(entry);
    var open = entry.querySelector('.feed__events > .feed__list');
    var folded = fold.querySelector('.feed__list');
    var left = Array.prototype.filter.call(folded.children, stands);
    var short = FIRST - Array.prototype.filter.call(open.children, stands).length;
    // With the gone ones before it, so the newest stay first if one of those is back.
    while (short > 0 && left.length > 0 && move(folded.firstElementChild, open)) {
      if (left[0].parentNode === open) {
        left.shift();
        short--;
      }
    }

    left = Array.prototype.filter.call(folded.children, stands);
    fold.hidden = left.length === 0;
    if (fold.hidden) {
      // The line that leads to what is older still stands without the fold.
      var older = fold.querySelector(':scope > p');
      if (older) fold.after(older);
      return;
    }

    var summary = fold.querySelector(':scope > summary');
    var fresh = left.filter(function (row) { return row.querySelector('.feed__head .tag--new'); }).length;
    var words = form(summary, 'older', left.length) + (fresh > 0 ? ' · ' + form(summary, 'new', fresh) : '');
    if (summary.textContent !== words) summary.textContent = words;
  }

  function look() {
    due = false;
    document.querySelectorAll('.feed').forEach(function (feed) {
      if (!watched.has(feed)) {
        watched.add(feed);
        new MutationObserver(soon).observe(feed, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
      }
      feed.querySelectorAll('.feed__item').forEach(settle);
    });
  }

  function soon() {
    if (!due) {
      due = true;
      requestAnimationFrame(look);
    }
  }

  function start() {
    look();
    window.Blazor?.addEventListener?.('enhancedload', look);
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start);
  else start();
})();
