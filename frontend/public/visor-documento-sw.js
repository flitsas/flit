/*
 * Bug #14912 — service worker RETIRADO («auto-baja»).
 *
 * El visor con nombre ya no usa service worker: el core-api entrega el PDF en una URL propia de vida corta.
 * Este archivo queda solo para que los navegadores que ya tenían registrado el worker anterior lo
 * actualicen, borren su caché y se desregistren. No intercepta ninguna petición.
 */
self.addEventListener("install", () => {
  self.skipWaiting();
});

self.addEventListener("activate", (event) => {
  event.waitUntil(
    (async () => {
      try {
        await caches.delete("flit-visor-documento");
      } finally {
        await self.registration.unregister();
      }
    })(),
  );
});
