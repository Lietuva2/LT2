// "@" in the writing box of an argument or a comment (design 8.33.7, 8.36): the words typed after it are told to the island, which
// lists the MPs and proposals they mean under the box; the one chosen is written into the text by its name or title, as plain words.
// The script only knows the caret and the keys: what is found, and what the text mentions, is the island's (MentionPick.razor).
//
// watch(id, owner):         starts listening to the box; owner.Typed(words) after "@", owner.Typed(null) when there is none any
//                           more, owner.Key(key) for the list's keys while the list is shown.
// suggest(id, list, option): the list shown under the box and its marked option, or null for no list.
// insert(id, text):         writes the text in place of "@" and the words after it.
// focus(id):                puts the caret back into the box.
// stop(id):                 stops listening.

const boxes = new Map();

// Keys that work the list while it is shown; otherwise they do what they always do in a text.
const KEYS = ["ArrowDown", "ArrowUp", "Enter", "Tab", "Escape"];

// "@" at the start of a word (so not in an address), and what follows it on the same line up to the caret.
const MENTION = /(?:^|[\s(\[„"'–-])@([^\n@]{0,60})$/u;

export function watch(id, owner) {
  const box = document.getElementById(id);
  if (box === null || boxes.has(id)) {
    return;
  }

  const listening = new AbortController();
  const state = { box, owner, listening, at: null, words: null, dismissed: null, list: null };
  boxes.set(id, state);
  const options = { signal: listening.signal };
  box.addEventListener("input", () => read(state), options);
  box.addEventListener("click", () => read(state), options);
  box.addEventListener("keyup", event => { if (event.key.startsWith("Arrow") || event.key === "Home" || event.key === "End") { read(state); } }, options);
  box.addEventListener("blur", () => tell(state, null, null), options);
  box.addEventListener("keydown", event => {
    if (state.list === null || event.isComposing || !KEYS.includes(event.key) || event.shiftKey) {
      return;
    }

    event.preventDefault();
    event.stopPropagation();
    if (event.key === "Escape") {
      state.dismissed = state.at;
      tell(state, null, null);
    } else {
      owner.invokeMethodAsync("Key", event.key);
    }
  }, options);
}

export function suggest(id, list, option) {
  const state = boxes.get(id);
  if (state === undefined) {
    return;
  }

  const appeared = state.list === null && list !== null;
  state.list = list;
  set(state.box, "aria-autocomplete", list === null ? null : "list");
  set(state.box, "aria-controls", list);
  set(state.box, "aria-activedescendant", option);
  if (list !== null) {
    const shown = document.getElementById(list);
    if (shown !== null) {
      place(shown, state.box);
      if (appeared) {
        shown.scrollIntoView({ block: "nearest" });
      }
    }

    document.getElementById(option)?.scrollIntoView({ block: "nearest" });
  }
}

export function insert(id, text) {
  const state = boxes.get(id);
  if (state === undefined || state.at === null) {
    return;
  }

  const { box, at } = state;
  const end = Math.max(box.selectionStart, at);
  box.focus({ preventScroll: true });
  box.setRangeText(text, at, end, "end");
  // The island's own binding reads the box on "input", as when a person types.
  box.dispatchEvent(new Event("input", { bubbles: true }));
}

export function focus(id) {
  boxes.get(id)?.box.focus({ preventScroll: true });
}

export function stop(id) {
  boxes.get(id)?.listening.abort();
  boxes.delete(id);
}

function read(state) {
  const { box } = state;
  const found = box.selectionStart === box.selectionEnd ? MENTION.exec(box.value.slice(0, box.selectionStart)) : null;
  if (found === null) {
    state.dismissed = null;
    tell(state, null, null);
    return;
  }

  // Escape closed the list for this "@": it stays closed until another one is typed.
  const at = box.selectionStart - found[1].length - 1;
  if (state.dismissed !== at) {
    state.dismissed = null;
    tell(state, at, found[1]);
  }
}

function tell(state, at, words) {
  // The same words at the same place, as when an arrow key that chose in the list is released: the choice stays.
  if (at === state.at && words === state.words) {
    return;
  }

  // What stands from "@" on is kept until the box changes, so a pressed option replaces it.
  state.at = at;
  state.words = words;
  state.owner.invokeMethodAsync("Typed", words);
}

// Right under the box, over what stands there: a phone's keyboard leaves little room below the text.
function place(list, box) {
  const field = box.getBoundingClientRect();
  const frame = (list.offsetParent ?? document.body).getBoundingClientRect();
  list.style.top = `${field.bottom - frame.top}px`;
  list.style.left = `${field.left - frame.left}px`;
  list.style.width = `${field.width}px`;
}

function set(element, name, value) {
  if (value === null || value === undefined) {
    element.removeAttribute(name);
  } else {
    element.setAttribute(name, value);
  }
}
