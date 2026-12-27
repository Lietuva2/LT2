// Phone notifications (design 8.34): what the account page's sheet and signing out ask of the browser. Notifications are turned on
// only by a press: the browser asks the person first, then the site's one service worker (/push-worker.js) is registered and
// subscribed with the site's public key. Turning them off, or signing out, ends the subscription and takes the worker away. The
// browser keeps both itself (design 8.22.1, "Slapukai ir naršyklės atmintis"); no storage is written here.
const WORKER = "/push-worker.js";

const supported = () => "serviceWorker" in navigator && "PushManager" in window && "Notification" in window;

// An iPhone or iPad tells a site's notifications only when it stands on the home screen; in a tab it has no PushManager.
// An iPad calls itself a Mac, and only it has a touch screen.
const isAppleMobile = () => /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);

const registration = async () => (await navigator.serviceWorker.getRegistrations()).find((r) => [r.active, r.waiting, r.installing].some((w) => w && new URL(w.scriptURL).pathname === WORKER));

const subscription = async () => (await registration())?.pushManager.getSubscription() ?? null;

// The device's id as the server knows it (PushRules.DeviceId): the SHA-256 of the subscription's address, hex.
const idOf = async (address) => {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(address));
  return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, "0")).join("");
};

const base64url = (buffer) => btoa(String.fromCharCode(...new Uint8Array(buffer))).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");

const bytes = (text) => Uint8Array.from(atob(text.replaceAll("-", "+").replaceAll("_", "/")), (c) => c.charCodeAt(0));

const sameKey = (existing, key) => {
  const theirs = existing.options?.applicationServerKey;
  return !theirs || base64url(theirs) === base64url(key);
};

// What this browser can do: "ready", "blocked" (the person refused before; only the browser's own settings change that),
// "home-screen" (an iPhone or iPad where the site is open in a tab) or "unsupported"; and the device's id while it is subscribed.
// A subscription made with another key of the site's than the one in force reaches nobody and counts as none.
export async function state(publicKey) {
  if (!supported()) return { support: isAppleMobile() ? "home-screen" : "unsupported", deviceId: null };
  if (Notification.permission === "denied") return { support: "blocked", deviceId: null };
  const current = await subscription();
  return { support: "ready", deviceId: current && sameKey(current, bytes(publicKey)) ? await idOf(current.endpoint) : null };
}

// Turns notifications on; called from a press, with the site's public key. The outcome is "on" with the subscription to send to
// the site, "blocked", "dismissed" (the browser's question was closed without an answer) or "failed" (the browser could not
// subscribe at its push service).
export async function enable(publicKey) {
  if (!supported()) return { outcome: "failed" };
  const answer = Notification.permission === "default" ? await Notification.requestPermission() : Notification.permission;
  if (answer !== "granted") return { outcome: answer === "denied" ? "blocked" : "dismissed" };
  try {
    const key = bytes(publicKey);
    await navigator.serviceWorker.register(WORKER);
    const worker = await navigator.serviceWorker.ready;
    let current = await worker.pushManager.getSubscription();
    if (current && !sameKey(current, key)) {
      await current.unsubscribe();
      current = null;
    }
    current ??= await worker.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key });
    return {
      outcome: "on",
      deviceId: await idOf(current.endpoint),
      endpoint: current.endpoint,
      p256dh: base64url(current.getKey("p256dh")),
      auth: base64url(current.getKey("auth")),
    };
  } catch (e) {
    await disable();
    return { outcome: "failed" };
  }
}

// Ends this browser's subscription, if it has one: nothing more is shown here, whoever signs in next.
export async function disable() {
  if (!("serviceWorker" in navigator)) return;
  try {
    const worker = await registration();
    if (!worker) return;
    await (await worker.pushManager?.getSubscription())?.unsubscribe();
    await worker.unregister();
  } catch (e) {
    /* The site forgets the device when its push service says the subscription ended, or when the person removes it. */
  }
}
