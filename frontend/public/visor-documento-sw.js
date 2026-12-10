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
const SCOPE = "/visor-documento/";
// Igual que VISOR_DOCUMENTO_VIDA_MS en lib/documents/open-document-tab.ts.
const VIDA_MS = 5 * 60 * 1000;

/** El id de la ruta empieza con la hora en que se guardó el PDF. */
function vencido(pathname, ahora) {
  const guardado = Number(pathname.slice(SCOPE.length).split("-")[0]);
  return !Number.isFinite(guardado) || ahora - guardado > VIDA_MS;
}

async function purgarVencidos() {
  const cache = await caches.open(CACHE);
  const ahora = Date.now();
  for (const req of await cache.keys()) {
    if (vencido(new URL(req.url).pathname, ahora)) await cache.delete(req);
  }
}

self.addEventListener("install", () => {
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(Promise.all([self.clients.claim(), purgarVencidos()]));
});

self.addEventListener("fetch", (event) => {
  const url = new URL(event.request.url);
  if (url.origin !== self.location.origin || !url.pathname.startsWith(SCOPE)) return;
  event.respondWith(
    (async () => {
      const cache = await caches.open(CACHE);
      if (vencido(url.pathname, Date.now())) {
        await cache.delete(url.pathname);
      } else {
        const guardado = await cache.match(url.pathname);
        if (guardado) return guardado;
      }
      return new Response("El documento ya no está disponible. Vuelve a abrirlo desde FLIT.", {
        status: 404,
        headers: { "content-type": "text/plain; charset=utf-8" },
      });
    })(),
  );
});
