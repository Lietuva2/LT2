/*
 * Design 8.35.3: a bill's entry in "Veikla" (component Components/Activity/ActivityFeed.razor) after a comment in it was deleted or hidden from
 * another row (CommentBubble.razor writes .feed__gone, and lt2.css takes the row away). "Dar 2 įvykiai · 1 neskaitytas" then counts what still
 * stands folded, and the next one comes out of the fold, so the newest three stay open. When a comment is back, the last open one goes into the fold
 * again, unless the person is writing in it.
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

  // Before the given row, or last. Moved without a blink where the browser can; else not while the person is in it, and it moves with the next change.
  function move(row, list, before) {
    if (list.moveBefore) {
      list.moveBefore(row, before);
      return true;
    }
    if (row.contains(document.activeElement)) return false;
    list.insertBefore(row, before);
    return true;
  }

  // Folding a row would hide what the person is at in it.
  function inUse(row) {
    return row.contains(document.activeElement)
      || Array.prototype.some.call(row.querySelectorAll('textarea, input[type="text"]'), function (box) { return box.value !== box.defaultValue; });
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
    while (short > 0 && left.length > 0 && move(folded.firstElementChild, open, null)) {
      if (left[0].parentNode === open) {
        left.shift();
        short--;
      }
    }

    // One is back: what came out for it goes in again, the last first, in the order it had.
    while (short < 0) {
      var last = open.lastElementChild;
      var stood = stands(last);
      if ((stood && inUse(last)) || !move(last, folded, folded.firstElementChild)) break;
      if (stood) short++;
    }

    left = Array.prototype.filter.call(folded.children, stands);
    fold.hidden = left.length === 0;
    // The line that leads to what is older still stands without the fold, and goes back with it.
    var older = entry.querySelector('.feed__events > p') || fold.querySelector(':scope > p');
    if (fold.hidden) {
      if (older) fold.after(older);
      return;
    }

    if (older && older.parentNode !== fold) fold.appendChild(older);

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
