// The visitors' server forms that ask for a code, the sign-in page's (design 6.2) and the pledge page's (design 8.30.2): a form marked data-botcheck carries the solved proof of work (design 6.4,
// js/lt2-botcheck.js) in its field marked data-botcheck-field. The work starts when the person first touches the form and is
// done, nearly always, before they press the button; the form goes once the field is filled. Without this script the field
// stays empty and the server refuses the form, which then says so. Nothing is stored. The listeners sit on the document, so
// they keep working when Blazor's enhanced navigation replaces the page's content.
import { prepare, take } from "./lt2-botcheck.js";

const formOf = (target) => (target instanceof Element ? target.closest("form[data-botcheck]") : null);

document.addEventListener("focusin", (event) => {
  const form = formOf(event.target);
  if (form) prepare(form.dataset.botcheck);
});

// A form that has sent its proof makes another before it can be sent again.
const release = (form) => {
  delete form.dataset.botcheckDone;
  form.removeAttribute("aria-busy");
};

document.addEventListener(
  "submit",
  async (event) => {
    const form = formOf(event.target);
    const field = form?.querySelector("[data-botcheck-field]");
    if (!form || !field) return;

    // Before Blazor or the browser sends it: solve, fill the field, then send the form as it is.
    event.preventDefault();
    event.stopImmediatePropagation();
    // Pressed again while the proof is being solved or the form is on its way (form.submit() below raises no submit event, so
    // this is always another press): one press, one request.
    if (form.getAttribute("aria-busy") === "true") return;
    form.setAttribute("aria-busy", "true");
    field.value = (await take(form.dataset.botcheck)) ?? "";
    form.dataset.botcheckDone = "true";
    form.submit();
    // The answer replaces the page. Still here after this long, the person stopped the page or lost the connection.
    setTimeout(() => release(form), 20_000);
  },
  true,
);

// Back to a page the browser kept as it was: its form has sent its proof, so it makes another.
addEventListener("pageshow", (event) => {
  if (!event.persisted) return;
  for (const form of document.querySelectorAll("form[data-botcheck-done]")) release(form);
});

// Design 8.30.5: an email's link to pay a pledge carries its code after the # (never in the address sent to the server); the
// code goes into the hidden field of the "Sumokėti pažadą" card, which is then shown and brought into view. The code itself
// is never shown. Without this script the card in <noscript> asks for it. Nothing is stored.
const fillCode = () => {
  const code = decodeURIComponent(location.hash.slice(1)).trim().toUpperCase();
  const field = document.getElementById("pledge-pay-code-input");
  const card = document.getElementById("pledge-pay-code");
  if (!field || !card || !/^LT2-[A-Z0-9]{4}$/.test(code)) return;
  field.value = code;
  card.hidden = false;
  card.scrollIntoView({ block: "center" });
};

addEventListener("hashchange", fillCode);
if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", fillCode);
else fillCode();
window.Blazor?.addEventListener?.("enhancedload", fillCode);

// Design 8.25.10 (owner, 2026-12-06): back from a counted payment, ticking or unticking "Rodyti ženklą „Rėmėjas“" sends its
// form at once. Without this script the form's button in <noscript> sends it. Nothing is stored.
document.addEventListener("change", (event) => {
  const box = event.target;
  const form = box instanceof HTMLInputElement && box.type === "checkbox" ? box.closest("form[data-submit-on-change]") : null;
  form?.requestSubmit();
});

// Design 8.30.5 (owner, 2026-12-06): back from paying before the payment is counted, the page asks the campaign with the
// payment's reference (data-payment-check) every 3 seconds for 2 minutes, then every 15 seconds up to 10 minutes, and reloads
// once it is counted. Nothing is stored.
const watchPayment = () => {
  const status = document.querySelector("[data-payment-check]");
  if (!status || status.dataset.watching === "true") return;
  status.dataset.watching = "true";
  const started = Date.now();
  const check = async () => {
    if (!status.isConnected) return;
    try {
      const answer = await fetch(status.dataset.paymentCheck, { headers: { Accept: "application/json" }, cache: "no-store" });
      if (answer.ok && (await answer.json()).paymentReceived === true) {
        location.reload();
        return;
      }
    } catch {
      // Offline for a moment: the next check tries again.
    }
    const waited = Date.now() - started;
    if (waited < 10 * 60 * 1000) setTimeout(check, waited < 2 * 60 * 1000 ? 3000 : 15000);
  };
  setTimeout(check, 3000);
};

if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", watchPayment);
else watchPayment();
window.Blazor?.addEventListener?.("enhancedload", watchPayment);

// Owner, 2026-12-06: a post lands at the top of the page, where its thanks and the pay button stand; a step still in the forms
// further down (the code's form, an error) is marked data-bring-into-view and brought into view instead. Without this script
// the page stays at the top.
const bringIntoView = () => document.querySelector("[data-bring-into-view]")?.scrollIntoView({ block: "center" });
if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", bringIntoView);
else bringIntoView();
window.Blazor?.addEventListener?.("enhancedload", bringIntoView);
