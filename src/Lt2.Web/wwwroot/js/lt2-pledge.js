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
