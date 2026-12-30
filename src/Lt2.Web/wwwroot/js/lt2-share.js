/*
 * Sharing a page's link. window.lt2Share.sheet, for an island: on a touch screen it opens the system's own share sheet with a
 * path of this site, and answers whether that was on the screen ("Pakviesti kitus", SidePicker.razor; owner, 2026-12-29); ready
 * says beforehand whether there is one to open.
 *
 * "Dalintis" on a page about one thing (component Lt2.Web/Components/Layout/ShareButton.razor; design 8.11.5; owner, 2026-12-29).
 * On a touch screen a press opens the system's own share sheet (navigator.share), so the link goes to whichever app the person
 * picks. Elsewhere, or where the browser has no share sheet or refuses it, the link is copied and the status beside the button
 * says so; when copying is refused too, the status shows the address to copy by hand.
 *
 * The address is the one in data-share on this site: never the address bar's, whose query or fragment is the reader's own.
 * Nothing is stored or sent. The one listener sits on the document, so a page brought by enhanced navigation works as well.
 */
(function () {
  'use strict';

  // Nobody closes a share sheet this soon after the press, in milliseconds.
  var NEVER_SHOWN = 400;

  function say(button, text) {
    var status = button.parentElement && button.parentElement.querySelector('[role="status"]');
    if (status) status.textContent = text;
  }

  async function copy(button, url) {
    try {
      await navigator.clipboard.writeText(url);
      say(button, button.getAttribute('data-copied'));
    } catch (e) {
      say(button, button.getAttribute('data-failed') + ' ' + url);
    }
  }

  function ready() {
    return typeof navigator.share === 'function' && matchMedia('(pointer: coarse)').matches;
  }

  // True once the sheet was on the screen, whether the person picked an app or closed it.
  async function sheet(path, title) {
    if (!ready()) return false;
    var pressed = performance.now();
    try {
      await navigator.share({ title: title || document.title, url: new URL(path, location.origin).href });
      return true;
    } catch (e) {
      // Given up at once: it was never on the screen.
      return e.name === 'AbortError' && performance.now() - pressed > NEVER_SHOWN;
    }
  }

  window.lt2Share = { ready: ready, sheet: sheet };

  document.addEventListener('click', async function (event) {
    var button = event.target instanceof Element ? event.target.closest('[data-share]') : null;
    if (!button) return;
    var path = button.getAttribute('data-share');
    say(button, '');
    // No sheet, or one that was never on the screen: the link is copied, so a press always shows something.
    if (!await sheet(path, button.getAttribute('data-share-title'))) await copy(button, new URL(path, location.origin).href);
  });
})();
