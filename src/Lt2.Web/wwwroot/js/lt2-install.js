/*
 * Design 8.34.3 (owner, 2026-12-31): the way to put the site on a phone's or a tablet's home screen, for a signed-in member. The
 * layout serves the account menu's item, the steps (InstallSteps.razor) and the line shown after "Sekti" or a vote
 * (InstallOffer.razor), all hidden; this script shows them where the site can be installed and is not yet.
 *
 * Android: the browser's own window (beforeinstallprompt), kept here until a press opens it. Where the browser gives none (an iPhone
 * or iPad, Firefox, Chrome in the first half minute of a visit), a press shows the steps instead. Inside another app's browser and on a
 * computer nothing is shown.
 *
 * The line comes only after the person's own "Sekti" on a bill or a side taken on one, stays until the page is left, and never comes
 * again in this browser once it was closed or its button pressed: local storage keeps "lt2-install", only then (design 8.22.1). The
 * menu's item and the part of "Profilis" (InstallPart.razor) stay. Nothing is sent.
 * Listeners sit on the document, so a page brought by enhanced navigation works as well.
 */
(function () {
  'use strict';

  var KEY = 'lt2-install';

  var agent = navigator.userAgent;
  // An iPad calls itself a Mac, and only it has a touch screen (as in lt2-push.js).
  var apple = /iPhone|iPad|iPod/.test(agent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  // Another app's own browser cannot install a site: on Android it says "wv", on an iPhone it does not name Safari.
  var kind = apple ? (/Safari\//.test(agent) ? 'apple' : null) : (/Android/.test(agent) && !/; wv\)/.test(agent) ? 'android' : null);

  var installed = navigator.standalone === true || matchMedia('(display-mode: standalone)').matches;

  // The browser's own install window, while it may still be opened (once).
  var prompt = null;

  // The page where the person just followed a bill or took a side, until they leave it.
  var offered = null;

  function here() {
    return location.pathname + location.search;
  }

  // Where the focus was before it went into the line; it goes back there.
  var before = null;

  function closed() {
    try {
      return window.localStorage.getItem(KEY) !== null;
    } catch (e) {
      return false;
    }
  }

  function closeForGood() {
    offered = null;
    try {
      window.localStorage.setItem(KEY, 'closed');
    } catch (e) {
      // No storage: closed on this page only.
    }
  }

  function show() {
    var can = kind !== null && !installed;
    document.querySelectorAll('[data-install-for]').forEach(function (part) { part.hidden = part.getAttribute('data-install-for') !== kind; });
    document.querySelectorAll('[data-install-item]').forEach(function (item) { item.hidden = !can; });
    document.querySelectorAll('[data-install-offer]').forEach(function (offer) {
      var on = can && offered === here() && !closed();
      var focused = !on && offer.contains(document.activeElement);
      offer.hidden = !on;
      if (focused && before && before.isConnected) before.focus({ preventScroll: true });
    });
  }

  function steps() {
    return document.getElementById('install-steps');
  }

  async function install(button) {
    var menu = button.closest('details');
    if (menu) {
      // The focus comes back to the menu's button, not to an item of a closed menu.
      menu.open = false;
      menu.querySelector('summary').focus();
    } else if (button.closest('[data-install-offer]')) {
      closeForGood();
    }

    var kept = prompt;
    prompt = null;
    if (kept) {
      try {
        await kept.prompt();
        installed = (await kept.userChoice).outcome === 'accepted' || installed;
        show();
        return;
      } catch (e) {
        // The browser would not open it: the steps, then.
      }
    }
    show();
    var dialog = steps();
    if (dialog && !dialog.open) dialog.showModal();
  }

  window.lt2Install = {
    // An island that has just put its part in the page (InstallPart.razor).
    show: show,
    // The person's own press followed a bill or took a side on one (FollowButton.razor, SideButtons.razor).
    offer: function () {
      offered = here();
      show();
    },
  };

  if (kind === null || installed) return;

  window.addEventListener('beforeinstallprompt', function (event) {
    // A page without our own way to install (a visitor's) leaves the browser to its own.
    if (!document.querySelector('[data-install-item]')) return;
    event.preventDefault();
    prompt = event;
  });

  window.addEventListener('appinstalled', function () {
    installed = true;
    show();
  });

  document.addEventListener('click', function (event) {
    var button = event.target instanceof Element ? event.target.closest('[data-install], [data-install-close], [data-install-done]') : null;
    if (!button) return;
    if (button.hasAttribute('data-install')) {
      install(button);
    } else if (button.hasAttribute('data-install-close')) {
      closeForGood();
      show();
    } else {
      steps().close();
    }
  });

  document.addEventListener('focusin', function (event) {
    var offer = event.target instanceof Element ? event.target.closest('[data-install-offer]') : null;
    if (offer && event.relatedTarget instanceof HTMLElement && !offer.contains(event.relatedTarget)) before = event.relatedTarget;
  });

  // Back while the steps are open: closed before the next page takes the place of this one.
  window.addEventListener('popstate', function () {
    var dialog = steps();
    if (dialog && dialog.open) dialog.close();
  });

  // Another page has come (or the same one, read again in place): the offer belongs to the visit it was made on and does not wait for a return.
  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') window.Blazor.addEventListener('enhancedload', function () {
    if (offered !== here()) offered = null;
    show();
  });

  // The browser may keep the page as it stands and give it back on a return (the back/forward cache): left all the same.
  window.addEventListener('pagehide', function () {
    offered = null;
    show();
  });

  // Opened in a tab while already installed: Chrome on Android says so (the manifest names itself in related_applications).
  if (typeof navigator.getInstalledRelatedApps === 'function') {
    navigator.getInstalledRelatedApps().then(function (apps) { installed = installed || apps.length > 0; }, function () { }).then(show);
  } else {
    show();
  }
})();
