// The site's one service worker (design 8.34), registered only when a member turns phone notifications on. It shows what the site
// sent and opens its page on a press. It answers no page's requests and keeps no copy of any page: nothing here works offline.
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
