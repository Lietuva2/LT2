// The sign-in page offers a saved passkey as soon as it opens (design 6.2). Its form (data-passkey-offer: where the request's
// options are asked for) makes the browser or the password manager show the passkey itself, in the address field's suggestions or
// in its own window. Without this a password manager knows of no passkey request, fills in the saved address and sends the form,
// which asks for a code by email. The request waits in js/passkeys.js, which is fetched only on that page; SignInFlow takes the
// answer and signs in, also when WebAssembly comes after the answer. Nothing is stored.
let offered = null; // the form the request waits for

const offer = async (again = false) => {
  const form = document.querySelector("form[data-passkey-offer]");
  if (form === offered && !again) return;
  const before = offered;
  offered = form;
  if (!form && !before) return;
  const passkeys = await import("./passkeys.js");
  // Another page came while the script was fetched: its own call goes on.
  if (offered !== form) return;
  if (!form) {
    passkeys.stopOffer();
    return;
  }

  // The form's own request-forgery token; the header is ApiHeaders.Antiforgery.
  const token = form.querySelector("input[name=__RequestVerificationToken]")?.value ?? "";
  await passkeys.offer(async (signal) => {
    const answer = await fetch(form.dataset.passkeyOffer, { method: "POST", headers: { "X-XSRF-TOKEN": token }, signal });
    return answer.ok ? answer.text() : null;
  });
};

offer();
window.Blazor?.addEventListener?.("enhancedload", () => offer());

// Back to a page the browser kept as it was: its request ended when the page was left.
addEventListener("pageshow", (event) => {
  if (event.persisted) offer(true);
});
