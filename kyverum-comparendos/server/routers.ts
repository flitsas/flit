import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { ROLES, canManageRole } from "@shared/roles";
import { clientKey } from "./auth/address";
import { hashPassword, passwordProblem, temporaryPassword, verifyAgainstDecoy, verifyPassword } from "./auth/passwords";
import { SESSION_COOKIE, sessionCookieOptions, signSession } from "./auth/session";
import { attempt, forgive } from "./auth/throttle";
import {
  EmailTakenError,
  audit,
  db,
  endSessions,
  getUserByEmail,
  getUserById,
  insertUser,
  listUsers,
  recordLogin,
  setPassword,
  updateUserFields,
  withUsersLock,
  type User,
} from "./db";
import { activosRouter } from "./activos";
import { alertasRouter } from "./alertas";
import { aprobacionesRouter } from "./aprobaciones";
import { autoridadesRouter } from "./autoridades";
import { conductoresRouter } from "./conductores";
import { impuestosRouter } from "./impuestos";
import { contratosRouter } from "./contratos";
import { locatarioRouter } from "./locatario";
import { empresasRouter, flotaRouter } from "./empresas";
import { estadisticasRouter } from "./estadisticas";
import { hojaVidaRouter } from "./hojaVida";
import { insistenciasRouter } from "./insistencias";
import { integracionesRouter } from "./integraciones";
import { pagosRouter } from "./pagos";
import { papeleriaRouter } from "./papeleria";
import { puntosRouter } from "./puntos";
import { peticionesRouter } from "./peticiones";
import { pesvRouter } from "./pesv";
import { sedeRouter } from "./sede/rutas";
import { seguimientoRouter } from "./seguimiento";
import { tareasRouter } from "./tareas";
import { trasladosRouter } from "./traslados";
import { vencimientosRouter } from "./vencimientos";
import { parse as parseCookies } from "cookie";
import { activeProcedure, huellaSesion, managerProcedure, publicProcedure, router, sessionProcedure, type Context } from "./trpc";

const email = z.string().trim().toLowerCase().max(320).email("Escribe un correo válido.");
const name = z.string().trim().min(2, "Escribe el nombre completo.").max(120);
const role = z.enum(ROLES);

function publicUser(user: User) {
  return {
    id: user.id,
    email: user.email,
    name: user.name,
    role: user.role,
    active: user.active,
    mustChangePassword: user.mustChangePassword,
    empresaId: user.empresaId,
    createdAt: user.createdAt.toISOString(),
    lastLoginAt: user.lastLoginAt ? user.lastLoginAt.toISOString() : null,
  };
}

async function openSession(ctx: Context, user: User): Promise<void> {
  ctx.res.cookie(SESSION_COOKIE, await signSession({ userId: user.id, tokenVersion: user.tokenVersion }), sessionCookieOptions());
}

const WRONG_LOGIN = "Correo o contraseña incorrectos.";
const TOO_MANY = "Demasiados intentos. Espera unos minutos e inténtalo de nuevo.";

const authRouter = router({
  me: publicProcedure.query(async ({ ctx }) => {
    if (!ctx.user) return null;
    const empresa = ctx.empresaId === null ? null : (await db().query<{ id: number; nit: string; nombre: string }>("SELECT id, nit, nombre FROM empresas WHERE id = $1", [ctx.empresaId])).rows[0] ?? null;
    return { ...publicUser(ctx.user), empresa, plataforma: ctx.user.empresaId === null };
  }),

  login: publicProcedure.input(z.object({ email, password: z.string().min(1).max(128) })).mutation(async ({ ctx, input }) => {
    const address = clientKey(ctx.req);
    const addressKey = `login-address:${address}`;
    const pairKey = `login:${input.email}|${address}`;
    const emailKey = `login-email:${input.email}`;
    // Se cuenta antes de verificar y con la dirección primero: una ráfaga no pasa entera ni gasta el cupo de otros.
    if (!(attempt(addressKey, 30) && attempt(pairKey, 5) && attempt(emailKey, 50))) {
      throw new TRPCError({ code: "TOO_MANY_REQUESTS", message: TOO_MANY });
    }
    const user = await getUserByEmail(input.email);
    const valid = user ? await verifyPassword(input.password, user.passwordHash) : await verifyAgainstDecoy(input.password);
    // Una cuenta de una empresa desactivada no entra.
    const inactiva = user?.empresaId != null && !(await db().query<{ activa: boolean }>("SELECT activa FROM empresas WHERE id = $1", [user.empresaId])).rows[0]?.activa;
    if (!user || !valid || !user.active || inactiva) {
      await audit({ actorId: null, action: "auth.login_failed", targetId: user?.id ?? null, address });
      throw new TRPCError({ code: "BAD_REQUEST", message: WRONG_LOGIN });
    }
    forgive(addressKey);
    forgive(pairKey);
    forgive(emailKey);
    await recordLogin(user.id);
    await audit({ actorId: user.id, action: "auth.login", targetId: user.id, address });
    await openSession(ctx, user);
    return { mustChangePassword: user.mustChangePassword };
  }),

  /**
   * «Salir» cierra solo la sesión de este navegador. Con `todas`, cierra además las de los demás dispositivos:
   * antes salir sacaba a todo el que compartiera la cuenta sin avisarle.
   */
  logout: publicProcedure.input(z.object({ todas: z.boolean().default(false) }).default({ todas: false })).mutation(async ({ ctx, input }) => {
    if (ctx.user) {
      if (input.todas) await endSessions(ctx.user.id);
      // Esta sesión deja de valer en el servidor, aunque la cookie siguiera guardada en algún lado.
      const token = parseCookies(ctx.req.headers.cookie ?? "")[SESSION_COOKIE];
      if (token) {
        await db().query("DELETE FROM sesiones_cerradas WHERE vence < now()");
        await db().query("INSERT INTO sesiones_cerradas (huella, vence) VALUES ($1, now() + interval '30 days') ON CONFLICT DO NOTHING", [huellaSesion(token)]);
      }
      await audit({ actorId: ctx.user.id, action: input.todas ? "auth.logout_all" : "auth.logout", targetId: ctx.user.id, address: clientKey(ctx.req) });
    }
    const { maxAge: _maxAge, ...options } = sessionCookieOptions();
    ctx.res.clearCookie(SESSION_COOKIE, options);
    return { ok: true };
  }),

  changePassword: sessionProcedure
    .input(z.object({ current: z.string().min(1).max(128), next: z.string().min(1).max(128) }))
    .mutation(async ({ ctx, input }) => {
      const address = clientKey(ctx.req);
      if (!attempt(`password:${ctx.user.id}`, 10)) throw new TRPCError({ code: "TOO_MANY_REQUESTS", message: TOO_MANY });
      if (!(await verifyPassword(input.current, ctx.user.passwordHash))) {
        throw new TRPCError({ code: "BAD_REQUEST", message: "La contraseña actual no coincide." });
      }
      const problem = passwordProblem(input.next);
      if (problem) throw new TRPCError({ code: "BAD_REQUEST", message: problem });
      if (input.next === input.current) throw new TRPCError({ code: "BAD_REQUEST", message: "La contraseña nueva debe ser distinta de la actual." });
      const updated = await setPassword(ctx.user.id, await hashPassword(input.next), false);
      await audit({ actorId: ctx.user.id, action: "auth.password_changed", targetId: ctx.user.id, address });
      // Las demás sesiones quedan cerradas; esta sigue con una credencial nueva.
      await openSession(ctx, updated);
      return { ok: true };
    }),
});

function assertCanManage(actor: User, target: User): void {
  // Una cuenta de empresa solo ve y administra cuentas de su misma empresa.
  if (actor.empresaId !== null && target.empresaId !== actor.empresaId) {
    throw new TRPCError({ code: "NOT_FOUND", message: "La cuenta no existe." });
  }
  if (!canManageRole(actor.role, target.role)) {
    throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede administrar una cuenta con ese rol." });
  }
}

const usersRouter = router({
  list: managerProcedure.query(async ({ ctx }) => (await listUsers(ctx.user.empresaId)).map(publicUser)),

  create: managerProcedure.input(z.object({ name, email, role, empresaId: z.number().int().positive().max(2_147_483_647).nullable().optional() })).mutation(async ({ ctx, input }) => {
    // La cuenta nueva queda en la empresa de quien la crea; solo la plataforma elige empresa (o ninguna).
    const empresaId = ctx.user.empresaId !== null ? ctx.user.empresaId : input.empresaId ?? null;
    if (empresaId !== null && !(await db().query("SELECT 1 FROM empresas WHERE id = $1", [empresaId])).rows[0]) {
      throw new TRPCError({ code: "BAD_REQUEST", message: "La empresa no existe." });
    }
    if (empresaId !== null && input.role === "superadmin") {
      throw new TRPCError({ code: "BAD_REQUEST", message: "El superusuario es de la plataforma y no pertenece a una empresa." });
    }
    if (!canManageRole(ctx.user.role, input.role)) {
      throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede crear cuentas con ese rol." });
    }
    const password = temporaryPassword();
    const passwordHash = await hashPassword(password);
    try {
      const created = await withUsersLock(async client => {
        const user = await insertUser({ name: input.name, email: input.email, role: input.role, passwordHash, mustChangePassword: true, createdBy: ctx.user.id, empresaId }, client);
        await audit({ actorId: ctx.user.id, action: "user.created", targetId: user.id, detail: { role: user.role }, address: clientKey(ctx.req) }, client);
        return user;
      });
      return { user: publicUser(created), temporaryPassword: password };
    } catch (error) {
      if (error instanceof EmailTakenError) throw new TRPCError({ code: "CONFLICT", message: "Ya existe una cuenta con ese correo." });
      throw error;
    }
  }),

  update: managerProcedure
    .input(z.object({ id: z.number().int().positive().max(2_147_483_647), name: name.optional(), role: role.optional(), active: z.boolean().optional() }))
    .mutation(async ({ ctx, input }) => {
      const updated = await withUsersLock(async client => {
        const target = await getUserById(input.id, client);
        if (!target) throw new TRPCError({ code: "NOT_FOUND", message: "La cuenta no existe." });
        const roleChanges = input.role !== undefined && input.role !== target.role;
        const activeChanges = input.active !== undefined && input.active !== target.active;
        const self = target.id === ctx.user.id;
        if (self && (roleChanges || activeChanges)) {
          throw new TRPCError({ code: "FORBIDDEN", message: "No puedes cambiar tu propio rol ni desactivar tu propia cuenta." });
        }
        // Cada quien puede corregir su propio nombre; para lo demás hace falta poder administrar ese rol.
        if (!self) assertCanManage(ctx.user, target);
        if (roleChanges && !canManageRole(ctx.user.role, input.role!)) {
          throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede asignar ese rol." });
        }
        // Un cambio de rol o de estado cierra las sesiones abiertas de esa cuenta.
        const user = await updateUserFields(target.id, { name: input.name, role: input.role, active: input.active }, roleChanges || activeChanges, client);
        const detail: Record<string, unknown> = {};
        if (input.name !== undefined && input.name !== target.name) detail.name = true;
        if (roleChanges) detail.role = { from: target.role, to: user.role };
        if (activeChanges) detail.active = user.active;
        await audit({ actorId: ctx.user.id, action: "user.updated", targetId: user.id, detail, address: clientKey(ctx.req) }, client);
        return user;
      });
      return publicUser(updated);
    }),

  resetPassword: managerProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647) })).mutation(async ({ ctx, input }) => {
    if (input.id === ctx.user.id) {
      throw new TRPCError({ code: "BAD_REQUEST", message: "Tu propia contraseña se cambia desde «Cambiar contraseña»." });
    }
    const password = temporaryPassword();
    const passwordHash = await hashPassword(password);
    const updated = await withUsersLock(async client => {
      const target = await getUserById(input.id, client);
      if (!target) throw new TRPCError({ code: "NOT_FOUND", message: "La cuenta no existe." });
      assertCanManage(ctx.user, target);
      const user = await setPassword(target.id, passwordHash, true, client);
      await audit({ actorId: ctx.user.id, action: "user.password_reset", targetId: user.id, address: clientKey(ctx.req) }, client);
      return user;
    });
    return { user: publicUser(updated), temporaryPassword: password };
  }),
});

export const appRouter = router({
  auth: authRouter,
  users: usersRouter,
  alertas: alertasRouter,
  aprobaciones: aprobacionesRouter,
  autoridades: autoridadesRouter,
  empresas: empresasRouter,
  estadisticas: estadisticasRouter,
  flota: flotaRouter,
  insistencias: insistenciasRouter,
  integraciones: integracionesRouter,
  pagos: pagosRouter,
  peticiones: peticionesRouter,
  seguimiento: seguimientoRouter,
  tareas: tareasRouter,
  vencimientos: vencimientosRouter,
  conductores: conductoresRouter,
  activos: activosRouter,
  hojaVida: hojaVidaRouter,
  pesv: pesvRouter,
  impuestos: impuestosRouter,
  contratos: contratosRouter,
  locatario: locatarioRouter,
  papeleria: papeleriaRouter,
  puntos: puntosRouter,
  traslados: trasladosRouter,
  sede: sedeRouter,
  // Reservado para verificar que una sesión con contraseña propia llega a la aplicación.
  ping: activeProcedure.query(() => ({ ok: true })),
});

export type AppRouter = typeof appRouter;
export type PublicUser = ReturnType<typeof publicUser>;
