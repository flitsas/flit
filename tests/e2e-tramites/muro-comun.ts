import fs from "node:fs";
import path from "node:path";
import { randomUUID } from "node:crypto";
import { expect, test, type Browser, type BrowserContext, type Locator, type Page, type Request, type Route } from "@playwright/test";

/**
 * Apoyo común de los E2E del muro de mensajes por canal (F#15070 / F#15071). Fuentes, en orden de precedencia:
 * .claude/state/ola-muro-gestor/decisiones.md > spec-ui.md (literales y data-testid) > contrato-api.md (rutas, `?hilo=`).
 *
 * Modo de la API: la suite local real siempre hace falta para el login (hub OIDC) y para abrir la superficie (detalle del
 * trámite, bandeja del organismo, Operación). Lo que NO depende de datos reales (contenido y estado de los hilos, 429,
 * errores) se simula con `page.route` sobre las rutas del muro (R1-R10 del contrato) mediante `MuroSimulado`. Cada spec dice
 * en su cabecera si es «muro simulado» o «muro real».
 *
 * PII (Ley 1581): solo placeholders («Usuario de ejemplo · Organismo de ejemplo»). Los ids de datos y las credenciales
 * vienen de variables de entorno; nunca de context/muestras.
 */

export const APP = process.env.TRAMITES_URL ?? "http://127.0.0.1:3000";

// ---------- Usuarios y datos (solo por variables de entorno) ----------

export interface Credencial {
  nombre: string;
  usuario: string | undefined;
  clave: string | undefined;
}

/** Usuario de la empresa gestora del trámite (pasa el acceso de GET /api/v1/tramites/instances/{id}). */
export const GESTOR: Credencial = { nombre: "GESTOR", usuario: process.env.E2E_TRAM_GESTOR_USUARIO, clave: process.env.E2E_TRAM_GESTOR_CLAVE };
/** Usuario del organismo de tránsito asignado al trámite, con permiso de publicar en el muro. */
export const OT: Credencial = { nombre: "OT", usuario: process.env.E2E_TRAM_OT_USUARIO, clave: process.env.E2E_TRAM_OT_CLAVE };
/** Super Admin de plataforma. */
export const SA: Credencial = { nombre: "SA", usuario: process.env.E2E_TRAM_SA_USUARIO, clave: process.env.E2E_TRAM_SA_CLAVE };
/** AdminCompany de la cabeza de red de la compañía hija dueña de E2E_MURO_TRAMITE_HIJA_ID. */
export const CABEZA: Credencial = { nombre: "CABEZA", usuario: process.env.E2E_TRAM_CABEZA_USUARIO, clave: process.env.E2E_TRAM_CABEZA_CLAVE };

export const DATOS = {
  /** Trámite de la empresa de GESTOR, con organismo asignado y en RecibidosPorOrganismo (o posterior). */
  tramite: process.env.E2E_MURO_TRAMITE_ID,
  /** Tenant (compañía) dueño de E2E_MURO_TRAMITE_ID: lo usa el deep link de Operación del Super Admin (`&t=`). */
  tenant: process.env.E2E_MURO_TENANT_ID,
  /** Organismo de tránsito asignado a E2E_MURO_TRAMITE_ID (al que pertenece OT). */
  organismo: process.env.E2E_MURO_OT_ID,
  /** Trámite de una compañía hija de la red de CABEZA, y su tenant. */
  tramiteHija: process.env.E2E_MURO_TRAMITE_HIJA_ID,
  tenantHija: process.env.E2E_MURO_TENANT_HIJA_ID,
  /** Opcional: trámite real del gestor SIN organismo (borrador). Si no viene, «no disponible» se simula. */
  tramiteSinOrganismo: process.env.E2E_MURO_TRAMITE_SIN_OT_ID,
};

export function exigir(...credenciales: Credencial[]) {
  for (const c of credenciales) {
    test.skip(!c.usuario || !c.clave, `Faltan E2E_TRAM_${c.nombre}_USUARIO / E2E_TRAM_${c.nombre}_CLAVE`);
  }
}

export function exigirDatos(...claves: (keyof typeof DATOS)[]) {
  const nombres: Record<keyof typeof DATOS, string> = {
    tramite: "E2E_MURO_TRAMITE_ID",
    tenant: "E2E_MURO_TENANT_ID",
    organismo: "E2E_MURO_OT_ID",
    tramiteHija: "E2E_MURO_TRAMITE_HIJA_ID",
    tenantHija: "E2E_MURO_TENANT_HIJA_ID",
    tramiteSinOrganismo: "E2E_MURO_TRAMITE_SIN_OT_ID",
  };
  for (const k of claves) test.skip(!DATOS[k], `Falta ${nombres[k]}`);
}

// ---------- Sesión (una por usuario y worker: el hub invalida la anterior del mismo usuario) ----------

type Estado = Awaited<ReturnType<BrowserContext["storageState"]>>;
const sesiones = new Map<string, Estado>();

/** Login en el hub (OIDC) desde la app de Trámites; mismo patrón que frontend-diagnostico/e2e y frontend-impuestos/e2e. */
export async function entrar(page: Page, credencial: Credencial, destino = "/tramites") {
  await page.goto(`${APP}${destino}`);
  await page.waitForURL((url) => !url.href.startsWith(APP));
  await page.getByLabel(/correo|usuario/i).fill(credencial.usuario ?? "");
  await page.getByLabel("Contraseña", { exact: true }).fill(credencial.clave ?? "");
  await page.getByRole("button", { name: /ingresar|iniciar sesión/i }).click();
  await page.waitForURL((url) => url.href.startsWith(APP) && !url.pathname.startsWith("/api/") && !url.pathname.startsWith("/auth/"));
}

/**
 * Contexto con la sesión de `credencial`. Entra una sola vez por usuario en el worker y reutiliza el storageState: con
 * --workers=1 nunca hay dos logins del mismo usuario vivos a la vez.
 */
export async function abrirComo(browser: Browser, credencial: Credencial): Promise<{ context: BrowserContext; page: Page }> {
  const guardada = sesiones.get(credencial.nombre);
  const context = await browser.newContext(guardada ? { storageState: guardada } : {});
  const page = await context.newPage();
  if (!guardada) {
    await entrar(page, credencial);
    sesiones.set(credencial.nombre, await context.storageState());
  }
  return { context, page };
}

// ---------- URLs de cada superficie (spec-ui §1, contrato §5) ----------

export type HiloId = "gestor-organismo" | "gestor-plataforma" | "organismo-plataforma";

const conHilo = (ruta: string, hilo?: string) => (hilo ? `${ruta}${ruta.includes("?") ? "&" : "?"}hilo=${encodeURIComponent(hilo)}` : ruta);

/** Gestor: detalle del trámite (TramiteInstanceGate), tarjeta en #tramite-mensajes. */
export const urlGestor = (tramite: string, hilo?: string) => conHilo(`/tramites/${tramite}`, hilo);
/** Organismo: bandeja con el modal del trámite abierto (ClientProcedureDetailModal). */
export const urlOt = (organismo: string, tramite: string, hilo?: string) =>
  conHilo(`/admin/transit-offices/${organismo}/client-procedures?procedureId=${tramite}`, hilo);
/** Operación (Super Admin y cabeza de red): listado con el modal del trámite abierto (TramiteDetalleModal). */
export const urlOperacion = (tramite: string, tenant: string, hilo?: string) => conHilo(`/tramites?instanceId=${tramite}&t=${tenant}`, hilo);

// ---------- Localizadores (spec-ui §0-§3) ----------

/** Contenedor de cada superficie: el deep link lo desplaza a la vista (A-24). */
export const SECCION = {
  gestor: (page: Page) => page.locator("#tramite-mensajes"),
  ot: (page: Page) => page.getByTestId("ot-muro-mensajes-section"),
  superadmin: (page: Page) => page.getByTestId("superadmin-muro-mensajes-section"),
  cabeza: (page: Page) => page.getByTestId("cabeza-muro-mensajes-section"),
} as const;

/**
 * La tarjeta. Se conserva el testid actual de TramiteMuroMensajesCard (`tramite-muro-mensajes-card`); spec-ui no lo renombra.
 * FASE 3: si el carril fe1 lo cambia, ajustar solo aquí.
 */
export const tarjeta = (seccion: Locator) => seccion.getByTestId("tramite-muro-mensajes-card");
export const barra = (card: Locator) => card.getByRole("tablist", { name: "Canales de mensajes del trámite" });
export const pestana = (card: Locator, rotulo: string) =>
  barra(card).getByRole("tab", { name: new RegExp(`^${escapar(rotulo)}( \\(solo lectura\\))?$`, "i") });
export const compositor = (card: Locator) => card.getByRole("textbox", { name: /^Mensaje para / });
export const botonPublicar = (card: Locator) => card.getByRole("button", { name: "Publicar", exact: true });
export const historial = (card: Locator) => card.getByRole("log");

/**
 * Rótulos visibles de las pestañas, en orden. El kit los pone en MAYÚSCULAS por CSS y el de solo lectura lleva
 * «(solo lectura)» en sr-only; se comparan en minúsculas y sin ese sufijo.
 */
export async function rotulosPestanas(card: Locator): Promise<string[]> {
  const textos = await barra(card).getByRole("tab").allTextContents();
  return textos.map((t) => t.replace(/\(solo lectura\)/i, "").replace(/\s+/g, " ").trim().toLowerCase());
}

export function escapar(texto: string) {
  return texto.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

/** Texto único por corrida (sin PII), para encontrar el mensaje en el hilo real. */
export const textoUnico = (prefijo: string) => `${prefijo} E2E ${new Date().toISOString()} ${randomUUID().slice(0, 8)}`;

// ---------- Literales cerrados (spec-ui §2 + decisiones D-sec-1) ----------

export const LIT = {
  titulo: "Mensajes del trámite",
  publicado: "Mensaje publicado.",
  rateLimit: "Estás enviando mensajes muy rápido; espera un momento.",
  noDisponibleSinOrganismo: "Los mensajes se habilitan cuando el trámite tenga un organismo de tránsito asignado.",
  noDisponibleSinRecibir: "Los mensajes se habilitan cuando el organismo de tránsito reciba el trámite.",
  noDisponibleFallback: "Este canal aún no está disponible para este trámite.",
  errorCargaTitulo: "No se pudieron cargar los mensajes",
  errorCargaCuerpo: "Revisa tu conexión e inténtalo de nuevo.",
  reintentar: "Reintentar",
  errorPublicar: "No se pudo publicar el mensaje. Tu texto sigue en el cuadro; inténtalo de nuevo.",
  soloLecturaCabeza: (empresaHija: string) =>
    `Solo lectura: tu empresa consulta este trámite de ${empresaHija} y no puede publicar mensajes.`,
  soloLecturaSa: "Solo lectura: la plataforma supervisa este canal, pero no publica ni recibe avisos en él.",
  vacioOrganismo: "Aún no hay mensajes con el organismo de tránsito. Escribe el primero en el cuadro de abajo.",
  vacioEmpresaYOrganismo: "Aún no hay mensajes entre la empresa gestora y el organismo de tránsito.",
  sinDestinatarioOrganismo:
    "Mensaje publicado. El organismo de tránsito no tiene correos de aviso configurados; verá el mensaje al abrir el trámite.",
  ayudaCabeza: (empresaHija: string) => `Consulta de los mensajes del trámite de ${empresaHija}.`,
};

// ---------- Muro simulado con page.route (contrato §1-§4) ----------

/** Familia de rutas del muro según quién llama (contrato §1). */
export type Familia = "gestor" | "red" | "ot" | "sa";

const RUTA_MURO =
  /\/api\/v1\/(tramites\/network\/instances|tramites\/instances|admin\/ot\/client-procedures|superadmin\/tramites\/instances)\/([^/?#]+)\/messages(?:\/([^/?#]+))?(?:[?#].*)?$/;

const FAMILIA_POR_PREFIJO: Record<string, Familia> = {
  "tramites/network/instances": "red",
  "tramites/instances": "gestor",
  "admin/ot/client-procedures": "ot",
  "superadmin/tramites/instances": "sa",
};

/** Hilo por defecto de cada familia de rutas (contrato §1). */
const HILO_POR_DEFECTO: Record<Familia, HiloId> = {
  gestor: "gestor-organismo",
  red: "gestor-organismo",
  ot: "organismo-plataforma",
  sa: "organismo-plataforma",
};

/** Hilos visibles por familia, en el orden de spec-ui §1, y si son de solo lectura. */
const HILOS: Record<Familia, { thread: HiloId; readOnly: boolean }[]> = {
  gestor: [
    { thread: "gestor-organismo", readOnly: false },
    { thread: "gestor-plataforma", readOnly: false },
  ],
  red: [
    { thread: "gestor-organismo", readOnly: true },
    { thread: "gestor-plataforma", readOnly: true },
  ],
  ot: [
    { thread: "organismo-plataforma", readOnly: false },
    { thread: "gestor-organismo", readOnly: false },
  ],
  sa: [
    { thread: "organismo-plataforma", readOnly: false },
    { thread: "gestor-plataforma", readOnly: false },
    { thread: "gestor-organismo", readOnly: true },
  ],
};

export interface PeticionMuro {
  metodo: string;
  familia: Familia;
  hilo: string;
  /** `thread` vino explícito en la query (no el por defecto de la ruta). */
  hiloExplicito: boolean;
  url: string;
  /** La familia no es la esperada o el hilo no está permitido: el FE nunca debería pedirla (G3/G5). */
  prohibida: boolean;
}

export interface MensajeSimulado {
  id: string;
  thread: HiloId;
  authorSide: "SUPER_ADMIN" | "OT" | "GESTOR";
  authorDisplayName: string;
  authorEntityName: string | null;
  body: string;
  isOwnMessage: boolean;
}

export interface OpcionesMuro {
  /** Familia de rutas que la superficie bajo prueba DEBE usar. */
  familia: Familia;
  tramite: string;
  /** Mensajes iniciales por hilo. */
  mensajes?: Partial<Record<HiloId, MensajeSimulado[]>>;
  /** Simula «no disponible» (CF-8) en todos los hilos. */
  cannotPublishCode?: "organismo_no_asignado" | null;
  /** Hilos cuyo GET responde 500 (estado de error con reintento). Se limpia con `reparar()`. */
  getFalla?: HiloId[];
  /** El POST responde 429 sin cuerpo (rate limit `muro-mensajes-gestor`, D-sec-1). */
  post429?: boolean;
  /** El POST responde 201 con `dispatchStatus: "omitido"` (A-13). */
  despachoOmitido?: boolean;
  /** Destinatarios configurados para la contraparte (franja informativa). */
  counterpartHasRecipients?: boolean;
}

export const EMPRESA_EJEMPLO = "Empresa de ejemplo";
export const ORGANISMO_EJEMPLO = "Organismo de ejemplo";

/** Mensaje de ejemplo con placeholders (Ley 1581). */
export function mensaje(thread: HiloId, autor: "SUPER_ADMIN" | "OT" | "GESTOR", body: string, propio = false): MensajeSimulado {
  return {
    id: randomUUID(),
    thread,
    authorSide: autor,
    authorDisplayName: "Usuario de ejemplo",
    authorEntityName: autor === "SUPER_ADMIN" ? null : autor === "OT" ? ORGANISMO_EJEMPLO : EMPRESA_EJEMPLO,
    body,
    isOwnMessage: propio,
  };
}

/**
 * Intercepta TODAS las rutas del muro (R1-R10) en la página, responde según el contrato para la familia esperada y registra
 * cada petición. Una petición de otra familia o de un hilo no permitido se responde 404 (como el backend: fail-closed) y queda
 * marcada `prohibida`; los specs exigen que no haya ninguna (G3/G5/A-1).
 */
export class MuroSimulado {
  readonly peticiones: PeticionMuro[] = [];
  private readonly mensajes: Record<HiloId, MensajeSimulado[]>;

  constructor(private readonly opciones: OpcionesMuro) {
    this.mensajes = {
      "gestor-organismo": [...(opciones.mensajes?.["gestor-organismo"] ?? [])],
      "gestor-plataforma": [...(opciones.mensajes?.["gestor-plataforma"] ?? [])],
      "organismo-plataforma": [...(opciones.mensajes?.["organismo-plataforma"] ?? [])],
    };
  }

  async instalar(page: Page) {
    await page.route(RUTA_MURO, (route) => this.responder(route));
  }

  reparar() {
    this.opciones.getFalla = [];
  }

  get prohibidas() {
    return this.peticiones.filter((p) => p.prohibida);
  }

  /**
   * Hilos pedidos por GET, en orden de primera aparición y sin repetir (el modo estricto de React en dev puede duplicar el
   * GET del montaje; eso no es una pestaña de más).
   */
  get hilosPedidos(): string[] {
    return [...new Set(this.peticiones.filter((p) => p.metodo === "GET" && !p.prohibida).map((p) => p.hilo))];
  }

  /** Cuántos GET se hicieron a `hilo` (para comprobar que volver a una pestaña ya cargada no vuelve a pedir). */
  getsDe(hilo: HiloId): number {
    return this.peticiones.filter((p) => p.metodo === "GET" && p.hilo === hilo).length;
  }

  get escrituras() {
    return this.peticiones.filter((p) => p.metodo !== "GET");
  }

  private async responder(route: Route) {
    const req: Request = route.request();
    const m = RUTA_MURO.exec(new URL(req.url()).pathname);
    if (!m) return route.continue();
    const familia = FAMILIA_POR_PREFIJO[m[1]];
    const messageId = m[3];
    const thread = new URL(req.url()).searchParams.get("thread");
    const hilo = thread ?? HILO_POR_DEFECTO[familia];
    const permitido = HILOS[familia].find((h) => h.thread === hilo);
    const prohibida = familia !== this.opciones.familia || !permitido;
    this.peticiones.push({ metodo: req.method(), familia, hilo, hiloExplicito: thread !== null, url: req.url(), prohibida });

    if (prohibida) {
      return json(route, 404, { code: "tramite_o_mensaje_no_encontrado", error: "No encontrado." });
    }
    const hiloId = hilo as HiloId;

    if (req.method() === "GET") {
      if (this.opciones.getFalla?.includes(hiloId)) return json(route, 500, { code: "error_interno", error: "detalle del servidor" });
      return json(route, 200, this.resultado(familia, hiloId));
    }
    if (familia === "red" || permitido.readOnly) {
      return json(route, 403, familia === "red" ? { error: "network_write_forbidden" } : { code: "hilo_solo_lectura", error: "Solo lectura." });
    }
    if (req.method() === "POST") {
      if (this.opciones.post429) return route.fulfill({ status: 429, body: "" });
      if (this.opciones.cannotPublishCode) return json(route, 409, { code: "organismo_no_asignado", error: "No disponible." });
      const body = (req.postDataJSON() as { body?: string } | null)?.body ?? "";
      const lado = familia === "gestor" ? "GESTOR" : familia === "ot" ? "OT" : "SUPER_ADMIN";
      const nuevo = mensaje(hiloId, lado, body, true);
      this.mensajes[hiloId].push(nuevo);
      return json(route, 201, { ...this.item(nuevo), dispatchStatus: this.opciones.despachoOmitido ? "omitido" : "pendiente" });
    }
    if (req.method() === "PATCH") {
      const msg = this.mensajes[hiloId].find((x) => x.id === messageId);
      if (!msg) return json(route, 404, { code: "tramite_o_mensaje_no_encontrado", error: "No encontrado." });
      if (!msg.isOwnMessage) return json(route, 403, { code: "no_es_autor_del_mensaje", error: "No es el autor." });
      msg.body = (req.postDataJSON() as { body?: string } | null)?.body ?? msg.body;
      return json(route, 200, { ...this.item(msg), isEdited: true, dispatchStatus: null });
    }
    return route.continue();
  }

  private resultado(familia: Familia, hilo: HiloId) {
    const codigo = this.opciones.cannotPublishCode ?? null;
    const capacidades = HILOS[familia].map((h) => ({
      thread: h.thread,
      readOnly: h.readOnly,
      canPublish: !h.readOnly && !codigo,
      cannotPublishCode: h.readOnly ? "hilo_solo_lectura" : codigo,
    }));
    const propia = capacidades.find((c) => c.thread === hilo)!;
    const sinOrganismo = codigo === "organismo_no_asignado";
    return {
      procedureInstanceId: this.opciones.tramite,
      referenceNumber: "RAD-EJEMPLO-0001",
      thread: hilo,
      transitOfficeId: familia === "ot" || familia === "sa" ? (sinOrganismo ? null : randomUUID()) : null,
      transitOfficeName: sinOrganismo ? null : ORGANISMO_EJEMPLO,
      companyName: EMPRESA_EJEMPLO,
      maxCharacters: 500,
      canPublish: propia.canPublish,
      readOnly: propia.readOnly,
      cannotPublishCode: propia.cannotPublishCode,
      cannotPublishReason: propia.cannotPublishCode ? "texto del servidor que la UI no pinta" : null,
      counterpartHasRecipients: propia.canPublish ? (this.opciones.counterpartHasRecipients ?? true) : false,
      counterpartRecipientsCount: familia === "sa" ? 2 : null,
      availableThreads: capacidades,
      messages: this.mensajes[hilo].map((x) => this.item(x)),
    };
  }

  private item(m: MensajeSimulado) {
    return {
      id: m.id,
      procedureInstanceId: this.opciones.tramite,
      thread: m.thread,
      authorSide: m.authorSide,
      authorDisplayName: m.authorDisplayName,
      authorEntityName: m.authorEntityName,
      body: m.body,
      isEdited: false,
      createdAt: "2026-12-14T10:00:00-05:00",
      editedAt: null,
      isOwnMessage: m.isOwnMessage,
      revisions: [],
      dispatchStatus: null,
    };
  }
}

function json(route: Route, status: number, body: unknown) {
  return route.fulfill({ status, contentType: "application/json", body: JSON.stringify(body) });
}

/**
 * Registra las peticiones REALES al muro (sin interceptarlas) para comprobar G3/G5 contra la suite: ningún GET a un hilo que
 * el actor no puede ver.
 */
export function espiarMuro(page: Page): { hilo: string; familia: Familia; metodo: string }[] {
  const vistas: { hilo: string; familia: Familia; metodo: string }[] = [];
  page.on("request", (req) => {
    const url = new URL(req.url());
    const m = RUTA_MURO.exec(url.pathname);
    if (!m) return;
    const familia = FAMILIA_POR_PREFIJO[m[1]];
    vistas.push({ familia, metodo: req.method(), hilo: url.searchParams.get("thread") ?? HILO_POR_DEFECTO[familia] });
  });
  return vistas;
}

// ---------- Tema, axe y capturas (patrón de frontend-diagnostico/e2e/saneamiento-comun.ts) ----------

export type Tema = "claro" | "oscuro";
export const TEMAS: readonly Tema[] = ["claro", "oscuro"];
export const CAPTURAS = path.join(
  process.env.E2E_SALIDA ?? path.resolve(__dirname, "../../.claude/state/ola-muro-gestor/evidencias/e2e-local"),
  "capturas",
);

export async function ponerTema(page: Page, tema: Tema) {
  await page.evaluate((oscuro) => {
    localStorage.setItem("flit-theme", oscuro ? "dark" : "light");
    document.documentElement.classList.toggle("dark", oscuro);
  }, tema === "oscuro");
  await expect.poll(() => page.evaluate(() => document.documentElement.classList.contains("dark"))).toBe(tema === "oscuro");
}

function rutaAxe(): string {
  const pnpm = path.resolve(__dirname, "../../node_modules/.pnpm");
  for (const dir of fs.readdirSync(pnpm)) {
    const candidato = path.join(pnpm, dir, "node_modules/axe-core/axe.min.js");
    if (fs.existsSync(candidato)) return candidato;
  }
  throw new Error("axe-core no está en el workspace (dependencia de eslint-plugin-jsx-a11y)");
}

/** Violaciones de axe (WCAG 2.x A/AA) serias o críticas, limitadas a `selector` (la tarjeta del muro). */
export async function violacionesGraves(page: Page, selector: string) {
  if (!(await page.evaluate(() => "axe" in window))) await page.addScriptTag({ path: rutaAxe() });
  return page.evaluate(async (incluir) => {
    // @ts-expect-error axe se inyecta en la página
    const res = await window.axe.run(
      { include: [incluir] },
      { runOnly: { type: "tag", values: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] } },
    );
    return (res.violations as { id: string; impact: string; help: string; nodes: { target: string[] }[] }[])
      .filter((v) => v.impact === "serious" || v.impact === "critical")
      .map((v) => ({ id: v.id, impacto: v.impact, ayuda: v.help, nodos: v.nodes.slice(0, 5).map((n) => n.target.join(" ")) }));
  }, selector);
}

/** Captura y axe de la tarjeta en claro y en oscuro (aserciones blandas). Deja la página en claro. */
export async function revisarTemas(page: Page, card: Locator, nombre: string, selectorAxe: string) {
  fs.mkdirSync(CAPTURAS, { recursive: true });
  for (const tema of TEMAS) {
    await ponerTema(page, tema);
    await page.waitForTimeout(250);
    await card.screenshot({ path: path.join(CAPTURAS, `${nombre}-${tema}.png`) });
    const graves = await violacionesGraves(page, selectorAxe);
    expect.soft(graves, `axe en ${nombre} (${tema}): violaciones serias o críticas`).toEqual([]);
  }
  await ponerTema(page, "claro");
}
