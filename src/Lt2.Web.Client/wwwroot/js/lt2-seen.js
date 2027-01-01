// Which news stood on the screen (design 8.35.4). A row is seen once most of it, or half a screen of it, has stood in view for a second while
// the page was the one being looked at; its codes are then told to the island, a few at a time. What is folded, further down or scrolled
// past is not seen. Nothing is kept in the browser.
//
// watchRows(id, owner, most):     "Naujienos": the rows with data-news in the element.
// watchTexts(texts, owner, most): a bill's page: the bubbles of these texts ({ id, codes }), by the texts' elements (BillTextLinks).
// owner.Seen(codes) answers whether the server has them. Both answer an object whose stop() stops watching.

const STAYS = 1000;
const GATHERS = 500;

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
  return watch(document.body, owner, most, () => texts.flatMap(({ id, codes }) => {
    const text = ["reason-" + id, "comment-" + id.replaceAll("-", ""), "statement-" + id, "response-" + id].map((e) => document.getElementById(e)).find((e) => e !== null);
    return text === undefined ? [] : [[bubbleOf(text), codes]];
  }));
}

// A text's own bubble: its element holds the discussion under it as well. An answer without words has none of its own.
function bubbleOf(text) {
  const comment = text.closest(".comment");
  return [...text.querySelectorAll(".bubble")].find((b) => b.closest(".comment") === comment) ?? text;
}

function watch(list, owner, most, find) {
  const state = { owner, most, find, rows: new Map(), told: new Set(), waiting: new Set(), timer: 0, sending: false, listening: new AbortController() };
  state.observer = new IntersectionObserver((entries) => entries.forEach((e) => look(state, e)), { threshold: [0, 0.2, 0.4, 0.6, 0.8, 1] });
  rows(state);
  // "Rodyti daugiau", a discussion opened or read again bring more rows, and may make one row another's.
  let asked = 0;
  state.changes = new MutationObserver(() => { asked ||= requestAnimationFrame(() => { asked = 0; rows(state); }); });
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

  return {
    stop() {
      state.observer.disconnect();
      state.changes.disconnect();
      state.listening.abort();
      state.rows.forEach((row) => leave(row));
      tell(state);
    },
  };
}

function rows(state) {
  const there = new Map(state.find());
  state.rows.forEach((row, element) => {
    if (!there.has(element)) {
      leave(row);
      state.observer.unobserve(element);
      state.rows.delete(element);
    }
  });
  there.forEach((codes, element) => {
    const row = state.rows.get(element);
    if (row !== undefined && row.codes.join() === codes.join()) {
      return;
    }

    if (row !== undefined) {
      leave(row);
      state.observer.unobserve(element);
    }

    state.rows.set(element, { codes, timer: 0, seen: false });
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
  row.codes.filter((code) => !state.told.has(code)).forEach((code) => state.waiting.add(code));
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
