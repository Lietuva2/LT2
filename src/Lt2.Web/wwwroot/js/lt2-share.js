/*
 * "Dalintis" on a bill's page (component Lt2.Web/Components/Parliament/ShareBill.razor; design 8.11.5; owner, 2026-12-29).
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

  document.addEventListener('click', async function (event) {
    var button = event.target instanceof Element ? event.target.closest('[data-share]') : null;
    if (!button) return;
    var url = new URL(button.getAttribute('data-share'), location.origin).href;
    say(button, '');
    if (typeof navigator.share === 'function' && matchMedia('(pointer: coarse)').matches) {
      var pressed = performance.now();
      try {
        await navigator.share({ title: button.getAttribute('data-share-title'), url: url });
        return;
      } catch (e) {
        // The person closed the sheet. One given up at once was never on the screen: the link is copied, so a press always shows something.
        if (e.name === 'AbortError' && performance.now() - pressed > NEVER_SHOWN) return;
      }
    }
    await copy(button, url);
  });
})();
