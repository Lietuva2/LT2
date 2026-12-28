/*
 * A press before the page's script part has started (design 8.12.1; component Lt2.Web.Client/Appeals/SideButtons.razor). On a
 * first visit the side buttons are on the screen seconds before WebAssembly runs. This file remembers the press, says beside
 * the buttons to wait (the text is in the markup, data-early-text), and hands the pressed button's id to the island when it
 * starts: lt2Early.take(ids) answers the one of them that was pressed, once. The last press counts. A button already shown as
 * chosen is left alone: taking a side back waits for the island. Only while this page is open: nothing is stored or sent, and
 * another page forgets it.
 */
(function () {
  'use strict';

  var pressed = null;
  var page = null;

  document.addEventListener('click', function (e) {
    var button = e.target instanceof Element ? e.target.closest('[data-early-press]') : null;
    if (!button || button.getAttribute('aria-pressed') === 'true') return;
    pressed = button.id;
    page = location.pathname;
    var note = button.parentElement.nextElementSibling;
    if (note && note.dataset.earlyText) note.textContent = note.dataset.earlyText;
  });

  window.lt2Early = {
    take: function (ids) {
      if (pressed === null || page !== location.pathname || ids.indexOf(pressed) < 0) return null;
      var id = pressed;
      pressed = null;
      return id;
    }
  };
})();
