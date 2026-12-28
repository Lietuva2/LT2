// The site's one service worker (design 8.34), registered only when a member turns phone notifications on. It shows what the site
// sent, opens its page on a press, and tells the site this browser's new address when its push service gives it one. It answers no
// page's requests and keeps no copy of any page: nothing here works offline.
self.addEventListener("push", (event) => {
  let told;
  try {
    told = event.data?.json()?.notification;
  } catch (e) {
    told = undefined;
  }

  // A browser that gets a message and shows nothing loses the permission, so an unreadable one shows the site's name.
  const { title = "Lietuva 2.0", body = "", navigate = "/", lang = "lt", dir = "ltr", tag } = told ?? {};
  event.waitUntil(self.registration.showNotification(title, {
    body, lang, dir, tag, icon: "/img/app/icon-192.png", badge: "/img/app/badge-96.png", data: { navigate },
  }));
});

self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  const page = new URL(event.notification.data?.navigate ?? "/", self.location.origin);
  const address = page.origin === self.location.origin ? page.href : self.location.origin + "/";
  event.waitUntil((async () => {
    // A window that already shows the page comes forward; any other stays as it is, with whatever is being written there.
    const open = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
    const same = open.find((w) => w.url === address);
    return same ? same.focus() : self.clients.openWindow(address);
  })());
});

// The push service ended this browser's subscription or gave it another: without this the notifications would stop unnoticed. The
// site is told while the person is signed in here; otherwise they turn notifications on again. Nothing is shown. The site takes the
// new address only for a device it still has, so the event must say which address this browser had.
self.addEventListener("pushsubscriptionchange", (event) => {
  if (!event.oldSubscription) return;
  event.waitUntil((async () => {
    const replaces = await idOf(event.oldSubscription.endpoint);
    const asked = await fetch("/api/v1/me/phone-notices", { cache: "no-store" });
    const key = asked.ok ? (await asked.json()).publicKey : null;
    if (!key) return;
    const manager = self.registration.pushManager;
    const current = event.newSubscription ?? await manager.getSubscription() ?? await manager.subscribe({ userVisibleOnly: true, applicationServerKey: key });
    const { endpoint, keys } = current.toJSON();
    const { token } = await (await fetch("/api/v1/auth/antiforgery", { cache: "no-store" })).json();
    await fetch("/api/v1/me/phone-notices/devices", {
      method: "PUT",
      headers: { "Content-Type": "application/json", "X-XSRF-TOKEN": token },
      body: JSON.stringify({ endpoint, p256dh: keys.p256dh, auth: keys.auth, replaces }),
    });
  })());
});

// The device's id as the server knows it (PushRules.DeviceId): the SHA-256 of the subscription's address, hex.
const idOf = async (address) => {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(address));
  return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, "0")).join("");
};
