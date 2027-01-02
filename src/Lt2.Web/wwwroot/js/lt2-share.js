/*
 * Sharing a page's link. window.lt2Share, for an island that has to read the link first ("Pakviesti kitus", SidePicker.razor;
 * owner, 2026-12-30): begin during the press, which gives the press its number; then, with that number, sheet opens the system's
 * own share sheet on a touch screen with a path of this site and answers whether that was on the screen; where it was not, copy
 * copies the address and answers whether it could. When the link could not be read, or the page is left, drop ends the press.
 *
 * One press shares at a time, the page's latest, "Dalintis" too: an earlier one still waiting for its link is given up, and sheet
 * and copy then do nothing and answer null, so a link that comes late never takes the place of the one copied after it.
 *
 * "Dalintis" on a page about one thing (component Lt2.Web/Components/Layout/ShareButton.razor; design 8.11.5; owner, 2026-12-29).
 * On a touch screen a press opens the system's own share sheet (navigator.share), so the link goes to whichever app the person
 * picks. Elsewhere, or where the browser has no share sheet or refuses it, the link is copied and the status beside the button
 * says so; when copying is refused too, the status shows the address to copy by hand.
 *
 * The address is the one in data-share on this site, which the page wrote (a list's with its filters): never the address bar's, whose
 * query or fragment is the reader's own. For a
 * signed-in member (data-share-code) their invitation code goes after its '#' (owner, 2027-01-01), read at the press, so a code replaced
 * meanwhile is never shared; when it does not work now, or the answer fails or is late, the plain address is shared.
 * Nothing is stored. The one listener sits on the document, so a page brought by enhanced navigation works as well.
 */
(function () {
  'use strict';

  // Nobody closes a share sheet this soon after the press, in milliseconds.
  var NEVER_SHOWN = 400;

  // How long a press waits for the invitation code, in milliseconds: a browser opens its share sheet only soon after a press.
  var CODE_WAIT = 2000;

  function say(button, text) {
    var status = button.parentElement && button.parentElement.querySelector('[role="status"]');
    if (status) status.textContent = text;
  }

  // The number of the page's latest press; 0 once it was dropped.
  var latest = 0;
  var presses = 0;

  // The latest press's copy, begun in the press and waiting for its text: Safari refuses one begun after a read from the server.
  var begun = null;

  // A new press: the earlier one's waiting copy is given up, so it writes nothing.
  function press() {
    if (begun) begun.giveUp(new Error('Given up.'));
    begun = null;
    latest = ++presses;
    return latest;
  }

  function begin() {
    var number = press();
    if (ready() || typeof ClipboardItem !== 'function') return number;
    var give, giveUp;
    var text = new Promise(function (resolve, reject) { give = resolve; giveUp = reject; });
    text.catch(function () { }); // given up: the browser is told through the item, the console need not be
    try {
      var written = navigator.clipboard.write([new ClipboardItem({ 'text/plain': text })]).then(function () { return true; }, function () { return false; });
      begun = { give: give, giveUp: giveUp, written: written };
    } catch (e) {
      // No waiting copy here: copy() writes the text when it has it.
    }
    return number;
  }

  // The press is over without a link. True when a later one had taken its place: there is then nothing to say of this one.
  function drop(number) {
    if (number !== latest) return true;
    press();
    latest = 0;
    return false;
  }

  // True once the address of a path on this site is on the clipboard; null when the press is not the latest any more.
  async function copy(path, number) {
    if (number !== latest) return null;
    var url = new URL(path, location.origin).href;
    var waiting = begun;
    begun = null;
    if (waiting) {
      waiting.give(new Blob([url], { type: 'text/plain' }));
      if (await waiting.written) return true;
      if (number !== latest) return null;
    }
    try {
      await navigator.clipboard.writeText(url);
      return true;
    } catch (e) {
      return false;
    }
  }

  function ready() {
    return typeof navigator.share === 'function' && matchMedia('(pointer: coarse)').matches;
  }

  // True once the sheet was on the screen, whether the person picked an app or closed it; null when the press is not the latest any more.
  async function sheet(path, title, number) {
    if (number !== latest) return null;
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

  // What follows the address in a member's link: '#kodas=' and their invitation code (LandingPath.ShareLink); '' without a working one.
  async function codePart(address) {
    try {
      var answer = await fetch(address, { headers: { Accept: 'application/json' }, cache: 'no-store', signal: AbortSignal.timeout(CODE_WAIT) });
      var mine = answer.ok ? await answer.json() : null;
      return mine && mine.usable && mine.code ? '#kodas=' + encodeURIComponent(mine.code) : '';
    } catch (e) {
      return '';
    }
  }

  window.lt2Share = { begin: begin, sheet: sheet, copy: copy, drop: drop };

  document.addEventListener('click', async function (event) {
    var button = event.target instanceof Element ? event.target.closest('[data-share]') : null;
    if (!button) return;
    var path = button.getAttribute('data-share');
    var ask = button.getAttribute('data-share-code');
    var title = button.getAttribute('data-share-title');
    var number = ask ? begin() : press();
    say(button, '');
    var code = ask ? await codePart(ask) : '';
    if (!button.isConnected) { // the page was left while the code was read
      drop(number);
      return;
    }
    path += code;
    // No sheet, or one that was never on the screen: the link is copied, so a press always shows something.
    if (await sheet(path, title, number)) return;
    var copied = await copy(path, number);
    if (copied === null) return; // pressed again, or another link asked for, meanwhile
    say(button, copied ? button.getAttribute(code ? 'data-copied-code' : 'data-copied') : button.getAttribute('data-failed') + ' ' + new URL(path, location.origin).href);
  });
})();
