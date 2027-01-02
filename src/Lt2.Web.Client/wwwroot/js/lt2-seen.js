// Which news stood on the screen (design 8.35.4). A row is seen once more than half of it, or half a screen of it, has stood in view for a second
// while the page was the one being looked at; its codes are then told to the island, a few at a time. What is folded, further down or scrolled
// past is not seen. Nothing is kept in the browser.
//
// watchRows(id, owner, most):     "Naujienos": the rows with data-news in the element.
// watchTexts(texts, owner, most): a bill's page: the bubbles of these texts ({ id, codes, revision }), by the texts' elements (BillTextLinks).
// owner.Seen(codes) answers whether the server has them. Both answer an object whose stop() stops watching.

const STAYS = 1000;
const GATHERS = 500;
// The longest a form with data-after-seen waits for what was seen to be told.
const WAITS = 1500;

export function watchRows(id, owner, most) {
  const list = document.getElementById(id);
  return watch(list, owner, most, () => {
    anew();
    return [...(list?.querySelectorAll("[data-news]") ?? [])].map((row) => [row, row.dataset.news.split(" ")]);
  });
}

// "Rodyti daugiau" says in the address when the visit began (News.razor). The page is there, so the address goes back to what a person would
// keep: read again, the page is a new visit, without what has been seen.
function anew() {
  const address = new URL(window.location.href);
  if (address.searchParams.has("nuo")) {
    address.searchParams.delete("nuo");
    window.history.replaceState(window.history.state, "", address);
  }
}

export function watchTexts(texts, owner, most) {
  return watch(document.body, owner, most, () => texts.flatMap(({ id, codes, revision }) => {
    const text = ["reason-" + id, "comment-" + id.replaceAll("-", ""), "statement-" + id, "response-" + id].map((e) => document.getElementById(e)).find((e) => e !== null);
    // The codes are of the text as it was when they were asked for: an earlier or a later one on the screen is not what they say.
    return text === undefined || (text.dataset.revision ?? null) !== (revision ?? null) ? [] : [[bubbleOf(text), codes]];
  }));
}

// A text's own bubble: its element holds the discussion under it as well. An answer without words has none of its own.
function bubbleOf(text) {
  const comment = text.closest(".comment");
  return [...text.querySelectorAll(".bubble")].find((b) => b.closest(".comment") === comment) ?? text;
}

function watch(list, owner, most, find) {
  const state = { owner, most, find, rows: new Map(), told: new Set(), waiting: new Set(), timer: 0, telling: null, going: false, passes: false, listening: new AbortController() };
  const signal = state.listening.signal;
  // Tells a row's height as it is first shown and whenever it changes (a fold or a discussion opened); nothing of what is folded.
  state.sizes = new ResizeObserver((entries) => entries.forEach((e) => {
    const row = state.rows.get(e.target);
    if (row !== undefined) {
      row.height = e.borderBoxSize[0].blockSize;
      aim(state, e.target, row);
    }
  }));
  rows(state);
  // "Rodyti daugiau", a discussion opened or read again bring more rows, and may make one row another's or its text another.
  let asked = 0;
  state.changes = new MutationObserver(() => { asked ||= requestAnimationFrame(() => { asked = 0; rows(state); }); });
  if (list !== null) {
    state.changes.observe(list, { childList: true, subtree: true, attributeFilter: ["data-news", "data-revision"] });
  }

  window.addEventListener("resize", () => state.rows.forEach((row, element) => aim(state, element, row)), { signal });
  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "hidden") {
      state.rows.forEach((row) => leave(row));
      tell(state);
    } else {
      // Observed anew, each is told where it stands now.
      state.rows.forEach((row, element) => aim(state, element, row));
    }
  }, { signal });
  document.addEventListener("submit", (e) => tellFirst(state, e), { capture: true, signal });

  return {
    stop() {
      state.sizes.disconnect();
      state.changes.disconnect();
      state.listening.abort();
      state.rows.forEach((row) => { leave(row); row.observer?.disconnect(); });
      tell(state);
    },
  };
}

function rows(state) {
  const there = new Map(state.find());
  state.rows.forEach((row, element) => {
    if (!there.has(element)) {
      drop(state, element, row);
    }
  });
  there.forEach((codes, element) => {
    const row = state.rows.get(element);
    if (row !== undefined && row.codes.join() === codes.join()) {
      return;
    }

    if (row !== undefined) {
      drop(state, element, row);
    }

    state.rows.set(element, { codes, height: 0, part: 0, observer: null, timer: 0, seen: false });
    state.sizes.observe(element);
  });
}

function drop(state, element, row) {
  leave(row);
  row.observer?.disconnect();
  state.sizes.unobserve(element);
  state.rows.delete(element);
}

// How much of the row must stand in view: more than half of it, or what fills half the window. An observer speaks only when its threshold is
// crossed, so the row has one of its own, at that very part of it, made again when the row's or the window's height changes. A second already
// running goes on, unless the old one had yet to say that the row went: the new observer says at once whether it still stands there.
function aim(state, element, row) {
  if (wasGone(row, row.observer?.takeRecords() ?? [])) {
    leave(row);
  }

  row.observer?.disconnect();
  row.observer = null;
  if (row.seen) {
    return;
  }

  if (row.height === 0) {
    leave(row);
    return;
  }

  row.part = Math.min(0.5, window.innerHeight / 2 / row.height);
  row.observer = new IntersectionObserver((entries) => {
    // Several at once say how it went and came since the last time: a second runs anew after each time it was gone.
    if (wasGone(row, entries) || document.visibilityState !== "visible") {
      leave(row);
    }

    // The last one is how it stands now.
    if (stands(row, entries[entries.length - 1]) && document.visibilityState === "visible" && row.timer === 0) {
      row.timer = setTimeout(() => seen(state, element, row), STAYS);
    }
  }, { threshold: row.part });
  row.observer.observe(element);
}

function stands(row, entry) {
  return entry.isIntersecting && entry.intersectionRatio >= row.part - 0.001;
}

function wasGone(row, entries) {
  return entries.some((entry) => !stands(row, entry));
}

function leave(row) {
  clearTimeout(row.timer);
  row.timer = 0;
}

// Asked again when the second is over: an observer may speak late, and may have yet to say that the row was gone in between.
function inView(element) {
  const box = element.getBoundingClientRect();
  const shown = Math.min(box.bottom, window.innerHeight) - Math.max(box.top, 0);
  return box.height > 0 && shown + 1 >= Math.min(box.height, window.innerHeight) / 2
    && document.visibilityState === "visible" && element.closest("details:not([open])") === null;
}

function seen(state, element, row) {
  row.timer = 0;
  if (wasGone(row, row.observer?.takeRecords() ?? []) || !inView(element)) {
    // Its observer speaks when it is back; made again, in case it has already.
    aim(state, element, row);
    return;
  }

  row.seen = true;
  row.observer?.disconnect();
  state.sizes.unobserve(element);
  row.codes.filter((code) => !state.told.has(code)).forEach((code) => state.waiting.add(code));
  // Counted from the first of them: more rows coming into view do not put it off.
  state.timer ||= setTimeout(() => tell(state), GATHERS);
}

// Tells all that is waiting; one telling at a time, and the answer comes when it is over. What the server did not take waits for the next one.
function tell(state) {
  clearTimeout(state.timer);
  state.timer = 0;
  state.telling ??= tellAll(state).finally(() => { state.telling = null; });
  return state.telling;
}

async function tellAll(state) {
  while (state.waiting.size > 0) {
    const codes = [...state.waiting].slice(0, state.most);
    let kept = false;
    try {
      kept = await state.owner.invokeMethodAsync("Seen", codes);
    } catch {
      // The island is gone, or the page is.
    }

    if (!kept) {
      return;
    }

    codes.forEach((code) => { state.waiting.delete(code); state.told.add(code); });
  }
}

// "Rodyti tik neskaitytas" (data-after-seen) asks the server what is unseen: what was seen until the press is told first. The form goes on its way
// when that is done, failed or not, or takes too long; without this script it goes at once.
function tellFirst(state, press) {
  const form = press.target;
  if (state.passes || state.waiting.size === 0 || !form.hasAttribute("data-after-seen")) {
    return;
  }

  press.preventDefault();
  press.stopImmediatePropagation();
  if (state.going) {
    return;
  }

  state.going = true;
  Promise.race([tell(state), new Promise((done) => { setTimeout(done, WAITS); })]).then(() => {
    state.going = false;
    if (form.isConnected && !state.listening.signal.aborted) {
      // The page may keep this watch: only this going passes.
      state.passes = true;
      form.requestSubmit();
      state.passes = false;
    }
  });
}
