/*
 * What a link carries after the '#' (design 6.8, 6.9, 8.11.5, 8.22.1), which the browser never sends: an invitation code
 * (a share line's link /seimas/XVP-0412#kodas=…, an invitation link /prisijungti#kodas=…) and, on a sign-in link, the page to
 * come back to (/prisijungti#tikslas=/seimas/XVP-0412). On whatever page such a link opens, this takes them into the tab's
 * session storage under the two keys the inventory lists for them ('lt2.invitation-code', BrowserKeys.InvitationCode, and
 * 'lt2.return-path', BrowserKeys.Landing) and removes them from the address bar, so the address copied from there or shared
 * again carries neither. The page to come back to is checked when it is used (LandingPath). Anything else after the '#' (a page
 * part) stays. So does the page to come back to of a link to confirming one's identity (design 6.2,
 * /paskyra/saugumas#identity&tikslas=…): it is that visit's alone, and kept only once the person goes to the provider
 * (Components/IdentityOrigin.cs). Storage may be refused (private windows, settings): then they are simply not kept.
 *
 * It also readies the sign-in page's own form, which works before WebAssembly has come: the kept invitation code goes into its
 * hidden field, with the line that says a link brought one; and a page made by posting that form is, read again, asked for
 * anew instead of posted again (a phone reads it again after the person has been in their email).
 */
(function () {
  'use strict';

  var KEYS = { kodas: 'lt2.invitation-code', tikslas: 'lt2.return-path' };
  var CONFIRMING = '/paskyra/saugumas';

  function take() {
    var hash = window.location.hash;
    if (!hash || hash.length < 2 || !/(^#|&)(kodas|tikslas)=/.test(hash)) return;

    var rest = [];
    hash.substring(1).split('&').forEach(function (pair) {
      var equals = pair.indexOf('=');
      var name = equals > 0 ? pair.substring(0, equals) : '';
      if (Object.prototype.hasOwnProperty.call(KEYS, name) && !(name === 'tikslas' && window.location.pathname === CONFIRMING)) {
        keep(KEYS[name], pair.substring(equals + 1));
      } else if (pair.length > 0) {
        rest.push(pair);
      }
    });

    var address = window.location.pathname + window.location.search + (rest.length > 0 ? '#' + rest.join('&') : '');
    if (address !== window.location.pathname + window.location.search + hash) replace(address);
  }

  function keep(key, text) {
    try {
      var value = decodeURIComponent(text.replace(/\+/g, ' ')).trim();
      if (value) window.sessionStorage.setItem(key, value);
    } catch (e) {
      // Not kept: the registration's last step asks for the code, and the person lands on the front page.
    }
  }

  function replace(address) {
    try {
      window.history.replaceState(window.history.state, '', address);
    } catch (e) {
      // A browser that refuses keeps the address as it is, which is harmless: what is after the '#' is never sent.
    }
  }

  function ready() {
    take();
    if (document.querySelector('#sign-in[data-posted]')) replace(window.location.pathname + window.location.hash);

    var field = document.querySelector('#sign-in-form [data-invitation-field]');
    if (!field) return;
    var code = null;
    try {
      code = window.sessionStorage.getItem(KEYS.kodas);
    } catch (e) {
      // As with no code.
    }

    if (!code) return;
    field.value = code;
    show('[data-invitation-brought]', true);
    show('[data-invitation-missing]', false);
  }

  function show(selector, shown) {
    var element = document.querySelector('#sign-in-form ' + selector);
    if (element) element.hidden = !shown;
  }

  ready();
  window.addEventListener('hashchange', ready);

  // This runs before Blazor's script, so that nothing reads the address first; a page reached inside the site comes later.
  document.addEventListener('DOMContentLoaded', function () {
    if (window.Blazor && typeof window.Blazor.addEventListener === 'function') window.Blazor.addEventListener('enhancedload', ready);
  });
})();
