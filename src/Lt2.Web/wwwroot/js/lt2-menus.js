/*
 * Design 8.16.1, the action row's "⋯" (component Lt2.Web.Client/Components/MoreMenu.razor), and design 8.3's moderator's
 * "Kiti veiksmai" (Lt2.Web.Client/Appeals/ModerationMenu.razor), placed the same way. Without this script the menu is
 * the browser's own popover: a press on "⋯" opens it in the middle of the screen, a press elsewhere or Escape closes it.
 * This script only places an open menu beside its "⋯": under it, its right edge at the trigger's right edge, above it when
 * there is no room below and room above, always inside the screen's width with a margin. The place is in the page's own
 * coordinates (menu--placed is position: absolute), so the menu scrolls with the page and stays at its trigger, and a menu
 * taller than the room below the trigger goes on below the screen's edge, to be scrolled to like the rest of the page.
 * It is placed again on resize and when an element inside the page that holds the trigger scrolls. Listeners sit on the
 * document, so a menu an island renders later works with nothing to wire. An island that starts replaces its prerendered
 * markup, an open menu with it: the menu that takes its place (the same id, on the same page) is opened again. Positions are set through the CSSOM
 * (element.style), which the Content-Security-Policy (style-src 'self') allows.
 */
(function () {
  'use strict';

  if (typeof HTMLElement === 'undefined' || !HTMLElement.prototype.hasOwnProperty('popover')) return;

  var MARGIN = 8;
  var GAP = 4;

  // The button that opens the menu ("⋯", or a moderator's "Kiti veiksmai", design 8.3); its items also name the menu, to close it.
  function triggerOf(menu) {
    return menu.id ? document.querySelector('[popovertarget="' + CSS.escape(menu.id) + '"]:is(.act__more, .menu__trigger)') : null;
  }

  function place(menu) {
    var trigger = triggerOf(menu);
    if (!trigger || !menu.matches(':popover-open')) return;
    var r = trigger.getBoundingClientRect();
    var vw = document.documentElement.clientWidth;
    var vh = window.innerHeight;
    menu.classList.add('menu--placed');
    var w = menu.offsetWidth;
    var h = menu.offsetHeight;
    // "⋯" ends its row, so its menu ends at its right edge; "Kiti veiksmai" (menu--start) starts its menu at its left edge.
    var wanted = menu.classList.contains('menu--start') ? r.left : r.right - w;
    var left = Math.max(MARGIN, Math.min(wanted, vw - w - MARGIN));
    // Under the trigger; above it only when it does not fit below the screen's edge and does fit above (in the screen).
    var top = r.bottom + GAP;
    if (top + h > vh - MARGIN && r.top - GAP - h >= MARGIN) top = r.top - GAP - h;
    menu.style.left = (left + window.scrollX) + 'px';
    menu.style.top = Math.max(MARGIN, top + window.scrollY) + 'px';
  }

  // The open menu, watched only while it is open: removed by its starting island, it is opened again in the new markup.
  var open = null; // { menu, path }
  var watcher = new MutationObserver(function () {
    if (!open || open.menu.isConnected) return;
    var again = open.path === location.pathname ? document.getElementById(open.menu.id) : null;
    unwatch();
    if (again && again.matches('.menu[popover]:not(:popover-open)')) again.showPopover();
  });

  function unwatch() {
    open = null;
    watcher.disconnect();
  }

  // "toggle" does not bubble: listen while it travels down.
  document.addEventListener('toggle', function (event) {
    var menu = event.target;
    if (!(menu instanceof Element) || !menu.classList.contains('menu')) return;
    if (event.newState === 'open') {
      place(menu);
      open = { menu: menu, path: location.pathname };
      watcher.observe(document.body, { childList: true, subtree: true });
    } else if (open && open.menu === menu) {
      unwatch();
    }
  }, true);

  // A link in a menu (a bill's reported comments) leads elsewhere on the same page, which does not close the menu by itself.
  document.addEventListener('click', function (event) {
    var link = event.target instanceof Element ? event.target.closest('.menu a.menu__item') : null;
    var menu = link && link.closest('.menu');
    if (menu && menu.matches(':popover-open')) menu.hidePopover();
  });

  var frame = 0;
  function placeOpen() {
    if (frame) return;
    frame = requestAnimationFrame(function () {
      frame = 0;
      document.querySelectorAll('.menu:popover-open').forEach(place);
    });
  }

  // The page's own scrolling moves the menu with it; only a scrolling element inside the page moves the trigger alone.
  window.addEventListener('scroll', function (event) {
    if (event.target !== document && event.target !== document.documentElement) placeOpen();
  }, { capture: true, passive: true });
  window.addEventListener('resize', placeOpen);
})();
