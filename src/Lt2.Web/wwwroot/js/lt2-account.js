// The page's small disclosures, marked data-nav-menu: "Paskyra" and "Moderavimas" in the header, "Daugiau" in the phone's bar
// (design 8.21) and a list's "Rikiuoti" (design 8.12.5). All are <details> whose contents the server rendered, so they open whole
// and without this script. With it each closes on Escape (focus back to its toggle), on a press outside it and when focus
// leaves it.
// Design 8.5.1 (owner, 2026-11-17): on a member's page the account's own GET /api/v1/me is read once per page load and, when
// it offers to take over an MP's profile (mpOffer), the hidden notice under the header is shown with the MP's name; the answer
// is kept in this page's memory only and applied again after Blazor's enhanced navigation. Nothing is stored. The same answer
// shows a staff account the box of a prepared summary to MPs (digestReview, design 8.19.2).
// Listeners sit on the document, so it keeps working when Blazor's enhanced navigation replaces the header.
(() => {
  const MENU = "details[data-nav-menu]";

  const fetchMe = async () => {
    const response = await fetch("/api/v1/me", { credentials: "same-origin", cache: "no-store", headers: { Accept: "application/json" } });
    return response.ok ? response.json() : null;
  };

  // This page's answer, asked for once by the notices below and taken by the islands (take). A refusal or a failure is not kept.
  let mine;
  const readMe = () => {
    if (!mine) {
      const read = fetchMe().then(
        (me) => { if (!me && mine === read) mine = undefined; return me; },
        (error) => { if (mine === read) mine = undefined; throw error; });
      mine = read;
    }
    return mine;
  };

  // The islands' own state (MyAccountState, PageAccount.cs) takes this page's answer instead of asking again, once a page
  // load: whatever they ask later may follow something the person did meanwhile, so it is asked of the server.
  let taken = false;
  window.lt2Account = {
    take: () => {
      if (taken || !mine) return null;
      taken = true;
      return mine;
    },
    // A name just saved on "Profilis" (Hello.razor), shown in the account item without loading the page again.
    named: (name) => {
      for (const item of document.querySelectorAll("[data-account-name]")) item.textContent = name;
    },
  };

  const close = (details, focusToggle) => {
    details.open = false;
    if (focusToggle) details.querySelector("summary")?.focus();
  };

  // The MP's name of the account's offer, once read; undefined until then, null when there is none.
  let offer;

  const applyOffer = () => {
    const notice = document.querySelector("[data-mp-offer-notice]");
    if (!notice) return;
    const skip = (notice.getAttribute("data-skip") || "").split(" ");
    const text = notice.querySelector("[data-mp-offer-text]");
    const on = typeof offer === "string" && !skip.includes(location.pathname.replace(/\/$/, "")) && text !== null;
    if (on) text.textContent = (text.getAttribute("data-format") || "").replace("{0}", offer);
    notice.hidden = !on;
  };

  // Design 8.19.2 (owner, 2026-11-17): the prepared summary to MPs for a staff account (digestReview), once read; null when none.
  let review;

  // "yyyy-MM-dd HH:mm" in Vilnius time, as the site writes dates in numbers.
  const vilnius = (iso) => {
    const parts = {};
    for (const p of new Intl.DateTimeFormat("en-GB", {
      timeZone: "Europe/Vilnius", year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", hourCycle: "h23",
    }).formatToParts(new Date(iso))) parts[p.type] = p.value;
    return `${parts.year}-${parts.month}-${parts.day} ${parts.hour}:${parts.minute}`;
  };

  // A Lithuanian count with its noun: forms "one|few|many", each with {0} for the number.
  const counted = (n, forms) => {
    const [one, few, many] = (forms || "{0}|{0}|{0}").split("|");
    const units = n % 10, tens = n % 100;
    return ((tens >= 11 && tens <= 19) || units === 0 ? many : units === 1 ? one : few).replace("{0}", String(n));
  };

  const applyReview = () => {
    const notice = document.querySelector("[data-digest-review-notice]");
    if (!notice) return;
    const text = notice.querySelector("[data-digest-review-text]");
    const skip = (notice.getAttribute("data-skip") || "").split(" ");
    const on = review && text !== null && !skip.includes(location.pathname.replace(/\/$/, ""));
    if (on) {
      text.textContent = (text.getAttribute("data-format") || "")
        .replace("{0}", vilnius(review.dueAt))
        .replace("{1}", counted(review.bills, text.getAttribute("data-bills")))
        .replace("{2}", counted(review.reasons, text.getAttribute("data-reasons")));
    }
    notice.hidden = !on;
  };

  const readNotices = async () => {
    // Only on a member's page: the notices are served to signed-in sessions only, so a visitor's browser asks nothing.
    if (!document.querySelector("[data-mp-offer-notice]")) return;
    try {
      const me = await readMe();
      const mp = me?.mpOffer;
      offer = mp ? `${mp.firstName} ${mp.lastName}` : null;
      review = me?.digestReview ?? null;
    } catch (e) {
      offer = null;
      review = null;
    }
    applyOffer();
    applyReview();
  };

  readNotices();
  if (window.Blazor && typeof window.Blazor.addEventListener === "function") {
    window.Blazor.addEventListener("enhancedload", () => {
      mine = undefined;
      taken = true;
      return offer === undefined ? readNotices() : (applyOffer(), applyReview());
    });
  }

  // Design 8.34: signing out in a browser that shows the account's notifications ends them there first (lt2-push.js), for a
  // second at most; then the form goes as it would have. Without notifications the form is left alone.
  document.addEventListener("submit", (event) => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || form.id !== "nav-sign-out") return;
    if (!("Notification" in window) || Notification.permission !== "granted") return;
    event.preventDefault();
    const ended = import("/js/lt2-push.js").then((push) => push.disable()).catch(() => {});
    Promise.race([ended, new Promise((done) => setTimeout(done, 1000))]).then(() => form.submit());
  });

  document.addEventListener("keydown", (event) => {
    if (event.key !== "Escape") return;
    for (const details of document.querySelectorAll(MENU)) {
      if (details.open) close(details, details.contains(document.activeElement));
    }
  });

  document.addEventListener("pointerdown", (event) => {
    for (const details of document.querySelectorAll(MENU)) {
      if (details.open && (!(event.target instanceof Node) || !details.contains(event.target))) close(details, false);
    }
  });

  document.addEventListener("focusout", (event) => {
    if (!(event.target instanceof Element)) return;
    for (const details of document.querySelectorAll(MENU)) {
      if (details.open && details.contains(event.target) && event.relatedTarget instanceof Node && !details.contains(event.relatedTarget)) {
        close(details, false);
      }
    }
  });
})();
