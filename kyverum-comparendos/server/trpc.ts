import { initTRPC, TRPCError } from "@trpc/server";
import type { CreateExpressContextOptions } from "@trpc/server/adapters/express";
import { createHash } from "node:crypto";
import { parse as parseCookies } from "cookie";
import { canManageUsers } from "@shared/roles";
import { SESSION_COOKIE, verifySession } from "./auth/session";
import { db, getUserById, type User } from "./db";

export type Context = {
  req: Pick<CreateExpressContextOptions["req"], "ip" | "socket" | "headers">;
  res: Pick<CreateExpressContextOptions["res"], "cookie" | "clearCookie">;
  user: User | null;
  /** Empresa sobre la que se trabaja: la de la cuenta o, para la plataforma, la que eligió ver. */
  empresaId: number | null;
  /** La plataforma pidió una empresa que no existe o está inactiva: no se cae en silencio en otra. */
  empresaInvalida?: boolean;
};

/** La sesión vale solo si la cuenta sigue activa y no cambió de contraseña ni de permisos después de entrar. */
export async function createContext({ req, res }: CreateExpressContextOptions): Promise<Context> {
  let user: User | null = null;
  try {
    const claims = await verifySession(parseCookies(req.headers.cookie ?? "")[SESSION_COOKIE]);
    const token = parseCookies(req.headers.cookie ?? "")[SESSION_COOKIE];
    const found = claims ? await getUserById(claims.userId) : null;
    if (found && found.active && found.tokenVersion === claims?.tokenVersion && !(await sesionCerrada(token)) && (await empresaActiva(found))) user = found;
  } catch {
    user = null;
  }
  if (!user) return { req, res, user, empresaId: null };
  const elegida = await resolverEmpresa(user, req);
  return { req, res, user, empresaId: elegida === "invalida" ? null : elegida, empresaInvalida: elegida === "invalida" };
}

/** Huella de una sesión, para poder cerrarla sin guardar la cookie. */
export const huellaSesion = (token: string) => createHash("sha256").update(token).digest("hex");
async function sesionCerrada(token: string | undefined): Promise<boolean> {
  if (!token) return false;
  const { rowCount } = await db().query("SELECT 1 FROM sesiones_cerradas WHERE huella = $1", [huellaSesion(token)]);
  return Boolean(rowCount);
}
/** Las cuentas de una empresa desactivada no entran ni operan; las de la plataforma no dependen de ninguna. */
async function empresaActiva(user: User): Promise<boolean> {
  if (user.empresaId === null) return true;
  const { rows } = await db().query<{ activa: boolean }>("SELECT activa FROM empresas WHERE id = $1", [user.empresaId]);
  return rows[0]?.activa === true;
}

/**
 * Una cuenta de empresa siempre trabaja sobre su empresa, pida lo que pida. Una cuenta de la plataforma elige
 * (cabecera `x-empresa` o parámetro `empresa` en las descargas) y, si no elige, ve la primera empresa activa.
 */
async function resolverEmpresa(user: User, req: CreateExpressContextOptions["req"]): Promise<number | null | "invalida"> {
  if (user.empresaId !== null) return user.empresaId;
  const raw = req.headers["x-empresa"] ?? (req.query as Record<string, unknown> | undefined)?.empresa;
  const pedida = Array.isArray(raw) ? raw[0] : raw;
  const asked = Number(pedida);
  try {
    if (pedida !== undefined && pedida !== "") {
      if (!(Number.isInteger(asked) && asked > 0 && asked <= 2_147_483_647)) return "invalida";
      const found = await db().query<{ id: number }>("SELECT id FROM empresas WHERE id = $1 AND activa", [asked]);
      return found.rows[0]?.id ?? "invalida";
    }
    const first = await db().query<{ id: number }>("SELECT id FROM empresas WHERE activa ORDER BY id LIMIT 1");
    return first.rows[0]?.id ?? null;
  } catch {
    return null;
  }
}

const t = initTRPC.context<Context>().create({
  // Un error interno nunca viaja al navegador con su detalle: en el registro queda solo su código.
  errorFormatter({ shape, error, path }) {
    // Un dato que no pasa la validación responde con un mensaje propio, sin el detalle técnico del validador.
    if (error.code === "BAD_REQUEST" && error.cause?.name === "ZodError") {
      const first = (error.cause as { issues?: { message?: string }[] }).issues?.[0]?.message ?? "";
      const own = /[áéíóúñ¿¡]|^Escribe|^Elige|^La |^El /.test(first) ? first : "Hay un dato inválido en la solicitud.";
      return { ...shape, message: own, data: { ...shape.data, stack: undefined } };
    }
    if (error.code !== "INTERNAL_SERVER_ERROR") return { ...shape, data: { ...shape.data, stack: undefined } };
    const cause = error.cause as { code?: unknown; name?: unknown } | undefined;
    console.warn(`[api] error interno en ${path ?? "?"}:`, String(cause?.code ?? cause?.name ?? "desconocido"));
    return { ...shape, message: "Ocurrió un error. Inténtalo de nuevo en unos minutos.", data: { ...shape.data, stack: undefined } };
  },
});

export const router = t.router;

/** Un texto con el carácter nulo o con mitades sueltas de un carácter no se puede guardar: se rechaza de entrada. */
const MALO = /\u0000|[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/;
function tieneMalo(value: unknown, depth = 0): boolean {
  if (typeof value === "string") return MALO.test(value);
  if (depth > 8 || value === null || typeof value !== "object") return false;
  return Object.entries(value).some(([key, item]) => MALO.test(key) || tieneMalo(item, depth + 1));
}
export const publicProcedure = t.procedure.use(async ({ getRawInput, next }) => {
  if (tieneMalo(await getRawInput())) throw new TRPCError({ code: "BAD_REQUEST", message: "El texto tiene caracteres que no se pueden guardar." });
  return next();
});

/** Con sesión, aunque todavía deba cambiar la contraseña temporal. */
export const sessionProcedure = publicProcedure.use(({ ctx, next }) => {
  if (!ctx.user) throw new TRPCError({ code: "UNAUTHORIZED", message: "Inicia sesión para continuar." });
  return next({ ctx: { ...ctx, user: ctx.user } });
});

/** Con sesión y contraseña propia: quien entró con una temporal solo puede cambiarla. */
export const activeProcedure = sessionProcedure.use(({ ctx, next }) => {
  if (ctx.user.mustChangePassword) throw new TRPCError({ code: "FORBIDDEN", message: "Cambia tu contraseña temporal para continuar." });
  return next();
});

/** Con una empresa sobre la cual trabajar. */
export const empresaProcedure = activeProcedure.use(({ ctx, next }) => {
  if (ctx.empresaInvalida) throw new TRPCError({ code: "PRECONDITION_FAILED", message: "La empresa elegida no existe o está inactiva. Elige otra en la barra superior." });
  if (ctx.empresaId === null) throw new TRPCError({ code: "PRECONDITION_FAILED", message: "Aún no hay empresas creadas." });
  return next({ ctx: { ...ctx, empresaId: ctx.empresaId } });
});

/** Con una empresa y una cuenta que administra: crear, cargar, cambiar o quitar. Una cuenta de consulta solo mira. */
export const gestionProcedure = empresaProcedure.use(({ ctx, next }) => {
  if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta es de consulta: no puede hacer cambios." });
  return next();
});

/**
 * Solo cuentas de la plataforma (sin empresa propia) que administran. `mensaje` dice qué es lo que solo hace la
 * plataforma, para que la respuesta a una cuenta de empresa sea la de esa acción.
 */
export const soloPlataforma = (mensaje: string) => activeProcedure.use(({ ctx, next }) => {
  if (ctx.user.empresaId !== null || !canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: mensaje });
  return next();
});
export const plataformaProcedure = soloPlataforma("Solo la plataforma administra empresas.");

export const managerProcedure = activeProcedure.use(({ ctx, next }) => {
  if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no administra usuarios." });
  return next();
});
