/*
 * Typed text that a reload would lose. window.lt2Unsaved:
 *   - keep(on), for the islands: while on, the browser asks before the tab is closed, reloaded or leaves the site, whichever
 *     page of the site it shows. A moderator's unfinished form is kept in the tab's memory across the pages (ModerationDrafts,
 *     design 8.12.3), so the question belongs to the tab and not to the bill's page;
 *   - pending(), for lt2-navigation.js: whether loading the page in full, after a deploy, would lose something now: such a kept
 *     form, or a text someone typed in a field this page still shows.
 * Nothing is stored; nothing of what is typed is read further than whether the field is empty.
 */
(function () {
  'use strict';

  var kept = false;
  var typed = new WeakSet();

  function leaving(event) {
    event.preventDefault();
    event.returnValue = true;
  }

  function keep(on) {
    if (on === kept) return;
    kept = on;
    if (on) window.addEventListener('beforeunload', leaving);
    else window.removeEventListener('beforeunload', leaving);
  }

  function pending() {
    return kept || Array.from(document.querySelectorAll('textarea')).some(function (field) {
      return typed.has(field) && field.value.trim() !== '';
    });
  }

  document.addEventListener('input', function (event) {
    if (event.target instanceof HTMLTextAreaElement) typed.add(event.target);
  }, true);

  window.lt2Unsaved = { keep: keep, pending: pending };
})();
