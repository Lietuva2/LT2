/*
 * Design 8.13.5: a bill's tags in a list stand on the line of its number, as many as fit whole (the styles keep the rest out of
 * sight). Where some do not fit this shows "…", a button that opens them all in the row. Which fit depends on the width, so it is
 * measured again when that changes, when the font has come and when Blazor has patched the page. What the person opened stays
 * open while they are on the page, also in a list grown or filtered in place. Without script all tags show.
 */
(function () {
  'use strict';

  var opened = new Set();
  var page = window.location.pathname;

  function fit(box) {
    var words = box.querySelector('.hashtags__words');
    var more = box.querySelector('.hashtags__more');
    if (!words || !more || words.children.length === 0) return;
    box.classList.remove('hashtags--none');
    words.style.maxWidth = '';
    more.hidden = true;
    box.classList.toggle('hashtags--open', opened.has(box.id));
    if (opened.has(box.id) || fitting(words) === words.children.length) return;
    more.hidden = false;
    // The button takes some of the room: how many fit beside it, and the button right after the last of them.
    var shown = fitting(words);
    if (shown === 0) {
      box.classList.add('hashtags--none');
      return;
    }
    var last = words.children[shown - 1];
    var space = parseFloat(getComputedStyle(last).marginInlineEnd) || 0; // with it, or the last one would wrap
    words.style.maxWidth = Math.ceil(last.getBoundingClientRect().right + space - words.getBoundingClientRect().left) + 'px';
  }

  // How many tags stand whole on the first line.
  function fitting(words) {
    var edge = words.getBoundingClientRect();
    var first = words.children[0].getBoundingClientRect().top;
    var n = 0;
    while (n < words.children.length) {
      var tag = words.children[n].getBoundingClientRect();
      if (tag.top > first + 1 || tag.right > edge.right + 1) break;
      n++;
    }
    return n;
  }

  // Watched is the row's line, whose width does not depend on what is shown in it.
  var lines = new ResizeObserver(function (entries) {
    entries.forEach(function (entry) { entry.target.querySelectorAll('.hashtags--line').forEach(fit); });
  });

  function start() {
    if (window.location.pathname !== page) {
      page = window.location.pathname;
      opened.clear();
    }
    lines.disconnect();
    document.querySelectorAll('.hashtags--line').forEach(function (box) {
      fit(box);
      lines.observe(box.parentElement);
    });
  }

  document.addEventListener('click', function (event) {
    var more = event.target instanceof Element ? event.target.closest('.hashtags__more') : null;
    if (!more) return;
    var box = more.closest('.hashtags--line');
    var words = box.querySelector('.hashtags__words');
    var shown = box.classList.contains('hashtags--none') ? 0 : fitting(words);
    opened.add(box.id);
    fit(box);
    words.children[shown].focus(); // the button is gone: the place goes on at the first tag it brought
  });

  start();
  if (document.fonts) document.fonts.ready.then(start);
  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') window.Blazor.addEventListener('enhancedload', start);
})();
