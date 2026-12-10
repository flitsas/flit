/*
 * Bug #14912 — visor de documentos con NOMBRE.
 *
 * El visor PDF del navegador toma el nombre del archivo de la URL (o de Content-Disposition). Un blob:
 * no tiene nombre y se ve —y se guarda— como un GUID. FLIT deja el PDF un momento en la caché del
 * navegador bajo /visor-documento/<id>/<nombre>.pdf y este service worker lo responde desde ahí, con
 * `Content-Disposition: inline; filename=...`. Solo atiende su alcance (/visor-documento/) y nunca va a
 * la red: la URL firmada del almacenamiento no queda en la barra de direcciones (Bug #14604).
 */
const CACHE = "flit-visor-documento";

self.addEventListener("install", () => {
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(self.clients.claim());
});

self.addEventListener("fetch", (event) => {
  const url = new URL(event.request.url);
  if (url.origin !== self.location.origin || !url.pathname.startsWith("/visor-documento/")) return;
  event.respondWith(
    (async () => {
      const cache = await caches.open(CACHE);
      const guardado = await cache.match(url.pathname);
      if (guardado) return guardado;
      return new Response("El documento ya no está disponible. Vuelve a abrirlo desde FLIT.", {
        status: 404,
        headers: { "content-type": "text/plain; charset=utf-8" },
      });
    })(),
  );
});
