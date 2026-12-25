import express from "express";
import fs from "node:fs";
import path from "node:path";
import { createExpressMiddleware } from "@trpc/server/adapters/express";
import { registerApiPublica } from "./apiPublica";
import { registerServicioPazYSalvo } from "./pazYSalvo";
import { sessionsConfigured } from "./auth/session";
import { programarAvisos } from "./avisos";
import { pingDb } from "./db";
import { registerExportar } from "./exportar";
import { registerPesv } from "./pesv";
import { registerInformeGerencial } from "./informeGerencial";
import { registerInformes } from "./informes";
import { registerInsistencia } from "./insistenciaPdf";
import { registerLocatario } from "./locatario";
import { registerPapeleria } from "./papeleria";
import { registerPuntos } from "./puntos";
import { registerTraslados } from "./traslados";
import { registerPeticiones } from "./peticionPdf";
import { appRouter } from "./routers";
import { createContext } from "./trpc";

const CONTENT_SECURITY_POLICY = [
  "default-src 'self'",
  "script-src 'self'",
  "style-src 'self' 'unsafe-inline'",
  "font-src 'self' data:",
  "img-src 'self' data:",
  "connect-src 'self'",
  "object-src 'none'",
  "base-uri 'self'",
  "form-action 'self'",
  "frame-ancestors 'none'",
].join("; ");

async function start() {
  const development = process.env.NODE_ENV === "development";
  const app = express();
  // Detrás del proxy local, req.ip debe ser la del visitante: el freno de intentos cuenta por dirección.
  app.set("trust proxy", "loopback");
  app.disable("x-powered-by");

  app.use((_req, res, next) => {
    res.setHeader("X-Content-Type-Options", "nosniff");
    res.setHeader("Referrer-Policy", "same-origin");
    res.setHeader("X-Frame-Options", "DENY");
    res.setHeader("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
    // En desarrollo Vite inyecta su propio código de recarga: la política va solo fuera de desarrollo.
    if (!development) res.setHeader("Content-Security-Policy", CONTENT_SECURITY_POLICY);
    next();
  });

  // Las respuestas de la API llevan datos de la sesión: ningún navegador ni proxy intermedio las guarda.
  app.use("/api", (_req, res, next) => {
    res.setHeader("Cache-Control", "no-store");
    next();
  });
  app.use("/locatario", (_req, res, next) => {
    res.setHeader("X-Robots-Tag", "noindex, nofollow");
    res.setHeader("Referrer-Policy", "no-referrer");
    next();
  });
  registerApiPublica(app);
  // Las cargas desde archivo van en tandas de hasta 2.000 filas: caben en 400 KB. El resto de la API, en 50 KB.
  const CARGAS = ["/api/trpc/impuestos.cargar", "/api/trpc/conductores.cargar", "/api/trpc/vencimientos.cargar", "/api/trpc/contratos.cargar", "/api/trpc/pagos.registrar", "/api/trpc/flota.agregar"];
  // Servicio de paz y salvo para el Centro de Soporte FLIT (clave propia; su cuerpo puede traer el recibo del impuesto,
  // por eso va antes del lector general de 50 KB, con el suyo de 8 MB).
  registerServicioPazYSalvo(app);
  app.use(CARGAS, express.json({ limit: "400kb" }));
  app.use(express.json({ limit: "50kb" }));

  app.get("/api/health", async (_req, res) => {
    const database = await pingDb();
    res.status(database ? 200 : 503).json({ status: database && sessionsConfigured() ? "ok" : "sin_servicio" });
  });

  registerInformes(app);
  registerInformeGerencial(app);
  registerExportar(app);
  registerPesv(app);
  registerInsistencia(app);
  registerLocatario(app);
  registerPeticiones(app);
  registerPapeleria(app);
  registerPuntos(app);
  registerTraslados(app);

  // Las operaciones que cambian datos solo se aceptan desde las propias páginas de la plataforma.
  app.use("/api/trpc", (req, res, next) => {
    if (req.method !== "GET") {
      const origin = req.headers.origin;
      let sameSite = false;
      try {
        const from = origin ? new URL(origin) : null;
        // Mismo anfitrión y, fuera de desarrollo, también https: un origen http del mismo nombre no es la plataforma.
        sameSite = from !== null && from.host === req.headers.host && (development || from.protocol === "https:" || from.hostname === "localhost");
      } catch {
        sameSite = false;
      }
      // Se exige el origen propio. No se mira el tipo de contenido: una operación sin datos (salir) llega sin cuerpo.
      if (!sameSite) {
        res.status(403).json({ error: "Origen no permitido" });
        return;
      }
    }
    next();
  });
  app.use("/api/trpc", createExpressMiddleware({ router: appRouter, createContext, allowBatching: false }));
  app.use("/api", (_req, res) => res.status(404).json({ error: "No existe" }));
  // Un cuerpo mal formado o demasiado grande responde en el formato de la API, sin traza ni rutas internas.
  app.use("/api", (error: { type?: string; status?: number }, _req: express.Request, res: express.Response, next: (error?: unknown) => void) => {
    if (res.headersSent) { next(error); return; }
    if (error?.type === "entity.too.large") { res.status(413).json({ error: "Lo que enviaste es demasiado grande. Divídelo en partes más pequeñas." }); return; }
    if (error?.type === "entity.parse.failed" || error?.status === 400) { res.status(400).json({ error: "La solicitud no tiene un formato válido." }); return; }
    console.warn("[api] error no controlado:", (error as Error)?.name ?? "error");
    res.status(500).json({ error: "Ocurrió un error. Inténtalo de nuevo en unos minutos." });
  });

  if (development) {
    const { createServer } = await import("vite");
    const vite = await createServer({ server: { middlewareMode: true }, appType: "spa" });
    app.use(vite.middlewares);
  } else {
    const publicDir = path.resolve(import.meta.dirname, "public");
    const indexHtml = fs.readFileSync(path.join(publicDir, "index.html"), "utf8");
    // Los archivos de /assets llevan huella en el nombre: se guardan un año. La página se pide siempre de nuevo.
    app.use("/assets", express.static(path.join(publicDir, "assets"), { immutable: true, maxAge: "365d", fallthrough: false }));
    app.use(express.static(publicDir, { index: false, maxAge: "1h" }));
    app.get("*", (_req, res) => {
      res.setHeader("Cache-Control", "no-cache");
      res.type("html").send(indexHtml);
    });
  }

  programarAvisos();
  const port = Number(process.env.PORT ?? 4120);
  app.listen(port, "127.0.0.1", () => console.log(`[comparendos] escuchando en 127.0.0.1:${port}`));
}

start().catch(error => {
  console.error("[comparendos] no arrancó:", error instanceof Error ? error.message : error);
  process.exit(1);
});
