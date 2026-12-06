// The pledge page's visitor forms (design 8.30.2): a form marked data-botcheck carries the solved proof of work (design 6.4,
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

document.addEventListener(
  "submit",
  async (event) => {
    const form = formOf(event.target);
    const field = form?.querySelector("[data-botcheck-field]");
    if (!form || !field || form.dataset.botcheckDone === "true") return;

    // Before Blazor or the browser sends it: solve, fill the field, then send the form as it is.
    event.preventDefault();
    event.stopImmediatePropagation();
    form.setAttribute("aria-busy", "true");
    field.value = (await take(form.dataset.botcheck)) ?? "";
    form.dataset.botcheckDone = "true";
    form.submit();
  },
  true,
);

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

// Design 8.25.10 (owner, 2026-12-06): back from a counted payment, ticking "Rodyti ženklą „Rėmėjas“" sends its form at once.
// Without this script the form's button in <noscript> sends it. Nothing is stored.
document.addEventListener("change", (event) => {
  const box = event.target;
  const form = box instanceof HTMLInputElement && box.type === "checkbox" && box.checked ? box.closest("form[data-submit-on-tick]") : null;
  form?.requestSubmit();
});
