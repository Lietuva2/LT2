/*
 * A press before the page's script part has started (design 8.12.1; component Lt2.Web.Client/Appeals/SideButtons.razor). On a
 * first visit the side buttons are on the screen seconds before WebAssembly runs. This file remembers the press, says beside
 * the buttons to wait (the text is in the markup, data-early-text), and hands the pressed button's id to the island when it
 * starts: lt2Early.take(number, ids) answers the one of them that was pressed on that bill (data-early-press), once. The last
 * press counts, on whichever pair it was: one on the button already shown as chosen forgets the press before it and takes
 * nothing back (that waits for the island). Only while this page is open: nothing is stored or sent, another page forgets it,
 * and a page that is being left (the address is the next one's already, its buttons still on the screen) takes no press.
 */
(function () {
  'use strict';

  var pressed = null; // { id, number, note }
  var path = location.pathname;
  var page = path + location.search;

  function forget() {
    if (pressed && pressed.note) pressed.note.textContent = '';
    pressed = null;
  }

  document.addEventListener('click', function (e) {
    var button = e.target instanceof Element ? e.target.closest('[data-early-press]') : null;
    if (!button || location.pathname !== path) return;
    forget();
    if (button.getAttribute('aria-pressed') === 'true') return;
    var note = button.parentElement.nextElementSibling;
    if (!note || !note.dataset.earlyText) note = null;
    pressed = { id: button.id, number: button.dataset.earlyPress, note: note };
    if (note) note.textContent = note.dataset.earlyText;
  });

  // Leaving: a followed link has changed the address by the time its click reaches the window; Back and Forward before popstate.
  function left() {
    if (location.pathname !== path) forget();
  }
  window.addEventListener('click', left);
  window.addEventListener('popstate', left);

  // Another page has come in place of this one (enhanced navigation keeps the document). This file runs before Blazor's.
  document.addEventListener('DOMContentLoaded', function () {
    if (!window.Blazor || typeof window.Blazor.addEventListener !== 'function') return;
    window.Blazor.addEventListener('enhancedload', function () {
      var now = location.pathname + location.search;
      if (now !== page) forget();
      page = now;
      path = location.pathname;
    });
  });

  window.lt2Early = {
    take: function (number, ids) {
      if (!pressed || location.pathname !== path || pressed.number !== number || ids.indexOf(pressed.id) < 0) return null;
      var id = pressed.id;
      pressed = null;
      return id;
    }
  };
})();
