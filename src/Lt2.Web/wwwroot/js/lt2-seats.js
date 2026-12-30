/*
 * Design 7.3: who sits where on a vote's seat map (component Lt2.Web.Client/Components/SeatMap.razor). Without this script
 * a seat is named by its <title>, which a browser shows only to a mouse that rests on it. This script names the seats itself,
 * with the same words, in one small box beside the seat:
 *  - a mouse over a seat names it; a click keeps the name there until a press elsewhere, a second click or Escape;
 *  - a tap does what a click does, for the seat nearest the finger (a seat is about 8px wide on a phone);
 *  - on a screen that has both, a touch ends what the resting mouse names, until the mouse moves again;
 *  - a finger held still names the seat under it, and then goes from seat to seat as it moves; the last name stays when the
 *    finger is lifted. A finger that moves at once scrolls the page, and two fingers zoom it, as anywhere else.
 * The box stands above the seat, and above the finger while one is on the map; beside the finger where there is no room above.
 * Touches are listened to on the map itself: only there may a move be stopped from scrolling (a listener that is not
 * passive), and the rest of the page scrolls without waiting for a script. A map that an enhanced navigation brings is found
 * on "enhancedload". Positions are set through the CSSOM (element.style), which the Content-Security-Policy (style-src
 * 'self') allows.
 */
(function () {
  'use strict';

  if (typeof HTMLElement === 'undefined' || !HTMLElement.prototype.hasOwnProperty('popover')) return;

  var HOLD = 300; // ms a finger rests before it names seats instead of scrolling
  var SLOP = 10; // px a resting finger may wander
  var REACH = 24; // px from a tap to the seat it means
  var MARGIN = 8;
  var GAP = 6;
  var LIFT = 32; // px between a finger and the box

  var wired = new WeakSet();
  var tip = null;
  var hovered = null; // the seat under the mouse or the held finger
  var kept = null; // the seat a click, a tap or a hold left named
  var finger = null; // { x, y } while a held finger names seats
  var press = null; // { x, y, timer } from a finger's touch until it is held, moved or lifted
  var touched = false; // whether the click to come is a tap's

  function shown() { return hovered || kept; }

  // The seat whose middle is nearest the point, no farther than reach (px).
  function nearest(map, x, y, reach) {
    var best = null;
    var least = reach;
    map.querySelectorAll('.seat').forEach(function (seat) {
      var r = seat.getBoundingClientRect();
      var away = Math.hypot(r.left + r.width / 2 - x, r.top + r.height / 2 - y);
      if (away <= least) {
        least = away;
        best = seat;
      }
    });
    return best;
  }

  // A mouse means the seat it is on or beside: seats stand about 1.7 of their side apart, so no gap between two is left unnamed.
  function under(map, x, y) {
    var seat = map.querySelector('.seat');
    if (!seat) return null;
    return nearest(map, x, y, seat.width.baseVal.value * map.getBoundingClientRect().width / map.viewBox.baseVal.width * 1.3);
  }

  function show() {
    var seat = shown();
    document.querySelectorAll('.seat--named').forEach(function (other) {
      if (other !== seat) other.classList.remove('seat--named');
    });
    if (!seat || !seat.isConnected) {
      if (tip && tip.isConnected && tip.matches(':popover-open')) tip.hidePopover();
      return;
    }
    seat.classList.add('seat--named');
    if (!tip || !tip.isConnected) {
      tip = document.createElement('div');
      tip.className = 'seat-tip';
      tip.setAttribute('popover', 'manual');
      tip.setAttribute('aria-hidden', 'true'); // the map is one image to a screen reader; the names are listed under it
      document.body.appendChild(tip);
    }
    var name = seat.querySelector('title');
    tip.textContent = name ? name.textContent : '';
    if (!tip.matches(':popover-open')) tip.showPopover();
    place(seat);
  }

  function place(seat) {
    var r = seat.getBoundingClientRect();
    var vw = document.documentElement.clientWidth;
    var vh = window.innerHeight;
    // From the corner, so the box takes its own width and not what is left beside its last place.
    tip.style.left = '0px';
    tip.style.top = '0px';
    tip.style.maxWidth = '';
    var w = tip.offsetWidth;
    var h = tip.offsetHeight;
    var left = r.left + r.width / 2 - w / 2;
    var top = Math.min(r.top - GAP, finger ? finger.y - LIFT : Infinity) - h;
    if (top < MARGIN) {
      if (finger) {
        // On the side with more room, in as many lines as that takes.
        var before = finger.x > vw / 2;
        tip.style.maxWidth = (before ? finger.x : vw - finger.x) - LIFT - MARGIN + 'px';
        w = tip.offsetWidth;
        h = tip.offsetHeight;
        top = MARGIN;
        left = before ? finger.x - LIFT - w : finger.x + LIFT;
      } else {
        top = r.bottom + GAP;
      }
    }
    tip.style.left = Math.max(MARGIN, Math.min(left, vw - w - MARGIN)) + 'px';
    tip.style.top = Math.max(MARGIN, Math.min(top, vh - h - MARGIN)) + 'px';
  }

  function forget() {
    hovered = null;
    kept = null;
    finger = null;
    letGo();
    show();
  }

  function letGo() {
    if (press) clearTimeout(press.timer);
    press = null;
  }

  function follow(map, x, y) {
    finger = { x: x, y: y };
    hovered = nearest(map, x, y, Infinity);
    show();
  }

  // The held finger is lifted: the last name stays, now beside its seat.
  function leave() {
    kept = hovered;
    hovered = null;
    finger = null;
    show();
  }

  function wire(map) {
    map.classList.add('seatmap--named');
    if (wired.has(map)) return;
    wired.add(map);

    map.addEventListener('pointermove', function (event) {
      if (event.pointerType === 'touch') return;
      var seat = under(map, event.clientX, event.clientY);
      if (seat === hovered) return;
      hovered = seat;
      show();
    });
    map.addEventListener('pointerleave', function (event) {
      if (event.pointerType === 'touch' || !hovered) return;
      hovered = null;
      show();
    });

    map.addEventListener('click', function (event) {
      var seat = touched ? nearest(map, event.clientX, event.clientY, REACH) : under(map, event.clientX, event.clientY);
      touched = false;
      kept = seat === kept ? null : seat;
      show();
    });

    map.addEventListener('touchstart', function (event) {
      letGo();
      touched = true;
      if (event.touches.length > 1) {
        if (finger) leave();
        return;
      }
      var at = event.touches[0];
      press = {
        x: at.clientX,
        y: at.clientY,
        timer: setTimeout(function () {
          var start = press;
          press = null;
          follow(map, start.x, start.y);
        }, HOLD)
      };
    }, { passive: true });
    map.addEventListener('touchmove', function (event) {
      var at = event.touches[0];
      if (finger) {
        if (event.cancelable) event.preventDefault();
        follow(map, at.clientX, at.clientY);
      } else if (press && Math.hypot(at.clientX - press.x, at.clientY - press.y) > SLOP) {
        letGo();
      }
    }, { passive: false });
    map.addEventListener('touchend', function (event) {
      letGo();
      if (!finger) return;
      // No click follows a hold, which would take its last seat for a tapped one.
      if (event.cancelable) event.preventDefault();
      leave();
    });
    map.addEventListener('touchcancel', function () {
      letGo();
      if (finger) leave();
    });
    // The phone's own long-press menu.
    map.addEventListener('contextmenu', function (event) {
      if (finger || press) event.preventDefault();
    });
  }

  function wireAll() {
    document.querySelectorAll('.seatmap').forEach(wire);
  }

  document.addEventListener('pointerdown', function (event) {
    if (event.pointerType !== 'touch') touched = false;
    else if (hovered && !finger) {
      // A finger takes over from the mouse, which may rest on another seat and says nothing until it moves.
      hovered = null;
      show();
    }
    if (kept && !(event.target instanceof Element && event.target.closest('.seatmap'))) forget();
  }, true);
  document.addEventListener('keydown', function (event) {
    if (event.key === 'Escape' && shown()) forget();
  });

  var frame = 0;
  function placeAgain() {
    if (frame || !shown()) return;
    frame = requestAnimationFrame(function () {
      frame = 0;
      var seat = shown();
      if (!seat || finger) return;
      var r = seat.getBoundingClientRect();
      if (r.bottom < 0 || r.top > window.innerHeight) forget();
      else place(seat);
    });
  }
  window.addEventListener('scroll', placeAgain, { capture: true, passive: true });
  window.addEventListener('resize', placeAgain);

  wireAll();
  // The page that comes may keep this one's map and change whose seat is whose: nothing stays named.
  window.Blazor?.addEventListener?.('enhancedload', function () {
    forget();
    wireAll();
  });
})();
