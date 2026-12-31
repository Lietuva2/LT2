// WebAuthn glue for passkeys. The server produces the options JSON (ASP.NET Core Identity) and checks the result;
// this module only converts between JSON and the browser API.
//
// The result is serialised defensively. Password managers (1Password and others) replace navigator.credentials and
// hand back their own credential objects, whose toJSON() may leave out clientExtensionResults or throw. Identity
// requires id, type, response and clientExtensionResults, so toJSON() is used when it works, the fields are read by
// hand when it does not, and clientExtensionResults is always present.

export function isSupported() {
  return typeof window.PublicKeyCredential === "function"
    && typeof PublicKeyCredential.parseCreationOptionsFromJSON === "function"
    && typeof PublicKeyCredential.parseRequestOptionsFromJSON === "function";
}

// One request at a time: a browser refuses a second one while the sign-in page's offer waits, so every other request ends it first.
export async function create(optionsJson) {
  endRequest();
  const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON(JSON.parse(optionsJson));
  return serialize(await navigator.credentials.create({ publicKey }));
}

export async function get(optionsJson) {
  endRequest();
  const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON(JSON.parse(optionsJson));
  return serialize(await navigator.credentials.get({ publicKey }));
}

// The sign-in page's offer (design 6.2; js/lt2-passkey.js): a request that waits, showing nothing itself, until the person picks a
// saved passkey in the address field's suggestions or in the password manager's window.
// The page's form (data-passkey-offer) stands for one visit of the sign-in page: this module outlives the page under enhanced
// navigation, so a picked passkey goes only to the one who waits on the same visit.
let waiting = null; // the offer's AbortController while it waits
let answer = null; // a picked passkey nobody has taken yet: { form, json }
let taker = null; // who waits for one: { form, resolve }, from offered()

const formNow = () => document.querySelector("form[data-passkey-offer]");

// ask(signal) resolves to the options' JSON, or to null when there are none to be had: then nothing is offered.
export async function offer(ask) {
  stopOffer();
  const form = formNow();
  const own = new AbortController();
  waiting = own;
  try {
    if (!isSupported() || !(await PublicKeyCredential.isConditionalMediationAvailable?.())) return;
    const optionsJson = await ask(own.signal);
    if (!optionsJson || own.signal.aborted) return;

    // The offer waits as long as the page is open. Browsers leave the options' time limit aside for such a request; password
    // managers may not, and would end it.
    const options = JSON.parse(optionsJson);
    delete options.timeout;
    const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON(options);
    const credential = await navigator.credentials.get({ publicKey, mediation: "conditional", signal: own.signal });

    // A password manager may answer a request that has been ended, or answer with nothing when its window is closed.
    if (!credential || own.signal.aborted) return;
    const json = serialize(credential);
    if (taker?.form === form) {
      taker.resolve(json);
      taker = null;
    } else {
      answer = { form, json };
    }
  } catch {
    // Ended, refused or offline: the address and the passkey button are still there.
  } finally {
    if (waiting === own) waiting = null;
  }
}

// Ends the offer and, when its page has been left, whoever waited there (with null). One who already waits on the page that is
// there now keeps waiting: an island may start before its page's offer does.
export function stopOffer() {
  endRequest();
  if (taker && taker.form !== formNow()) {
    taker.resolve(null);
    taker = null;
  }
}

function endRequest() {
  waiting?.abort();
  waiting = null;
  answer = null;
}

// The passkey picked in this page's offer, now or when it is; the newest caller gets it, an earlier one gets null, and so does one
// whose page is left.
export function offered() {
  taker?.resolve(null);
  taker = null;
  const form = formNow();
  if (!form) return null;
  if (answer?.form === form) {
    const { json } = answer;
    answer = null;
    return json;
  }

  return new Promise((resolve) => { taker = { form, resolve }; });
}

function serialize(credential) {
  if (!credential) {
    throw new Error("No credential was returned.");
  }

  let json = null;
  try {
    json = typeof credential.toJSON === "function" ? credential.toJSON() : null;
  } catch {
    json = null;
  }

  json = json && typeof json === "object" && json.response ? { ...json } : byHand(credential);
  if (!json.clientExtensionResults || typeof json.clientExtensionResults !== "object") {
    json.clientExtensionResults = extensionResults(credential);
  }

  json.id ??= credential.id ?? base64url(credential.rawId);
  json.type ??= credential.type ?? "public-key";
  return JSON.stringify(json);
}

function byHand(credential) {
  const r = credential.response;
  const response = { clientDataJSON: base64url(r.clientDataJSON) };
  if (r.attestationObject) {
    response.attestationObject = base64url(r.attestationObject);
    const transports = attempt(() => r.getTransports());
    if (Array.isArray(transports)) response.transports = transports;
    const authenticatorData = attempt(() => r.getAuthenticatorData());
    if (authenticatorData) response.authenticatorData = base64url(authenticatorData);
    const publicKey = attempt(() => r.getPublicKey());
    if (publicKey) response.publicKey = base64url(publicKey);
    const algorithm = attempt(() => r.getPublicKeyAlgorithm());
    if (typeof algorithm === "number") response.publicKeyAlgorithm = algorithm;
  } else {
    response.authenticatorData = base64url(r.authenticatorData);
    response.signature = base64url(r.signature);
    if (r.userHandle) response.userHandle = base64url(r.userHandle);
  }

  return {
    id: credential.id,
    rawId: base64url(credential.rawId),
    type: credential.type,
    authenticatorAttachment: credential.authenticatorAttachment ?? null,
    response,
    clientExtensionResults: extensionResults(credential),
  };
}

function extensionResults(credential) {
  const results = attempt(() => credential.getClientExtensionResults());
  return results && typeof results === "object" ? plain(results) : {};
}

// Extension results may hold buffers (for example prf); JSON carries them as base64url.
function plain(value) {
  if (value instanceof ArrayBuffer || ArrayBuffer.isView(value)) return base64url(value);
  if (Array.isArray(value)) return value.map(plain);
  if (value && typeof value === "object") {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, plain(item)]));
  }
  return value;
}

function attempt(read) {
  try {
    return read();
  } catch {
    return undefined;
  }
}

function base64url(buffer) {
  if (!buffer) return undefined;
  const bytes = buffer instanceof ArrayBuffer
    ? new Uint8Array(buffer)
    : new Uint8Array(buffer.buffer, buffer.byteOffset, buffer.byteLength);
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}
