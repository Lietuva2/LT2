// Which news stood on the screen (design 8.35.4). A row with data-news is seen once most of it, or half a screen of it, has stood in
// view for a second while the page was the one being looked at; its codes are then told to the island, a few at a time.
// What is folded, further down or scrolled past is not seen. Nothing is kept in the browser.
//
// watch(id, owner, most): watches the rows in the element; owner.Seen(codes) answers whether the server has them.
// stop():                 stops watching.

const STAYS = 1000;
const GATHERS = 500;

let now = null;

export function watch(id, owner, most) {
  stop();
  const state = { id, owner, most, rows: new Map(), told: new Set(), waiting: new Set(), timer: 0, sending: false, listening: new AbortController() };
  state.observer = new IntersectionObserver((entries) => entries.forEach((e) => look(state, e)), { threshold: [0, 0.2, 0.4, 0.6, 0.8, 1] });
  now = state;
  rows(state);
  // "Rodyti daugiau" brings more rows into the same list, and may make one row another's.
  state.changes = new MutationObserver(() => rows(state));
  const list = document.getElementById(id);
  if (list !== null) {
    state.changes.observe(list, { childList: true, subtree: true, attributeFilter: ["data-news"] });
  }

  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "hidden") {
      state.rows.forEach((row) => leave(row));
      tell(state);
    } else {
      state.rows.forEach((row, element) => {
        if (!row.seen) {
          // Observed anew, it is told where it stands now.
          state.observer.unobserve(element);
          state.observer.observe(element);
        }
      });
    }
  }, { signal: state.listening.signal });
}

export function stop() {
  if (now === null) {
    return;
  }

  const state = now;
  now = null;
  state.observer.disconnect();
  state.changes.disconnect();
  state.listening.abort();
  state.rows.forEach((row) => leave(row));
  tell(state);
}

function rows(state) {
  document.getElementById(state.id)?.querySelectorAll("[data-news]").forEach((element) => {
    const row = state.rows.get(element);
    if (row?.news === element.dataset.news) {
      return;
    }

    if (row !== undefined) {
      leave(row);
      state.observer.unobserve(element);
    }

    state.rows.set(element, { news: element.dataset.news, timer: 0, seen: false });
    state.observer.observe(element);
  });
}

function look(state, entry) {
  const row = state.rows.get(entry.target);
  if (row === undefined) {
    return;
  }

  const inView = entry.isIntersecting && document.visibilityState === "visible"
    && (entry.intersectionRatio >= 0.6 || entry.intersectionRect.height >= window.innerHeight / 2);
  if (!inView) {
    leave(row);
  } else if (row.timer === 0) {
    row.timer = setTimeout(() => seen(state, entry.target, row), STAYS);
  }
}

function leave(row) {
  clearTimeout(row.timer);
  row.timer = 0;
}

function seen(state, element, row) {
  row.seen = true;
  state.observer.unobserve(element);
  row.news.split(" ").filter((code) => code !== "" && !state.told.has(code)).forEach((code) => state.waiting.add(code));
  clearTimeout(state.timer);
  state.timer = setTimeout(() => tell(state), GATHERS);
}

async function tell(state) {
  clearTimeout(state.timer);
  if (state.sending || state.waiting.size === 0) {
    return;
  }

  state.sending = true;
  const codes = [...state.waiting].slice(0, state.most);
  let kept = false;
  try {
    kept = await state.owner.invokeMethodAsync("Seen", codes);
  } catch {
    // The island is gone, or the page is.
  }

  state.sending = false;
  if (kept) {
    codes.forEach((code) => { state.waiting.delete(code); state.told.add(code); });
    tell(state);
  }
}
