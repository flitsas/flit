/**
 * Radicación en línea del cambio de infractor con la sede electrónica: con la sesión que abre una persona o, si la
 * empresa guardó su cuenta, con la del sistema. Validar cada solicitud antes de enviarla, radicarla con confirmación
 * expresa (una o por lote), traer el estado de las ya radicadas y llevar el conductor de cada placa (cifrado).
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { canManageUsers } from "@shared/roles";
import { audit, db } from "../db";
import { empresaProcedure, router } from "../trpc";
import { ULTIMA_CARTA } from "../traslados";
import { TIPOS_DOC_CONDUCTOR } from "@shared/conductoresPlaca";
import {
  cargarConductores, claveSistema, codigosDeSede, confirmarLote, estadoCredencial, estaPreparando, guardarCredencial, loteDe, lugaresEmpresa, opcion,
  prepararEmpresa, quitarCredencial, recordarConductor, resumenConductores, sesionSistema, sincronizarEmpresa, texto,
} from "./automatica";
import { SedeError, sede, type Infraccion } from "./cliente";
import { IngresoError, abrirIngreso, cerrarIngreso, ingresar, olvidarSesion, otraImagen, sesionDe } from "./sesion";

/** «plataforma»: solo cuentas de la plataforma, mientras se termina de probar. «todos»: quien administra cada empresa. */
const MODO = () => process.env.SEDE_ELECTRONICA ?? "";
const habilitada = (user: { role: string; empresaId: number | null }) =>
  MODO() === "todos" ? canManageUsers(user.role as never) : MODO() === "plataforma" ? user.empresaId === null && canManageUsers(user.role as never) : false;
const procedimiento = empresaProcedure.use(({ ctx, next }) => {
  if (!habilitada(ctx.user)) throw new TRPCError({ code: "FORBIDDEN", message: "La radicación no está habilitada para tu cuenta." });
  return next({ ctx: { ...ctx, clave: `${ctx.empresaId}:${ctx.user.id}` } });
});
const propio = (error: unknown): never => {
  if (error instanceof TRPCError) throw error;
  if (error instanceof SedeError || error instanceof IngresoError) throw new TRPCError({ code: error instanceof SedeError && (error.status === 401 || error.status === 403) ? "UNAUTHORIZED" : "BAD_REQUEST", message: error.message });
  throw error;
};
/** La sesión de la persona si la abrió; si no, la del sistema con la cuenta guardada de la empresa. */
async function tokenPara(ctx: { clave: string; empresaId: number }): Promise<string> {
  const propia = sesionDe(ctx.clave);
  if (propia) return propia.token;
  const { rows } = await db().query("SELECT 1 FROM sede_credenciales WHERE empresa_id = $1", [ctx.empresaId]);
  if (!rows.length) throw new TRPCError({ code: "UNAUTHORIZED", message: "Guarda la cuenta de la empresa o activa la radicación para continuar." });
  return (await sesionSistema(ctx.empresaId).catch(propio)).token;
}
const numero = z.string().regex(/^[0-9]{20}$/, "El número del comparendo debe tener 20 dígitos.");
const conductor = z.object({ tipoDocumento: z.string().trim().min(1).max(12).regex(/^[A-Za-z0-9]+$/), numeroDocumento: z.string().trim().regex(/^[A-Za-z0-9]{2,20}$/, "Revisa el número de documento del conductor.") });
const resumen = (i: Infraccion) => ({ estado: texto(i.estadoComparendo), placa: texto(i.placaVehiculo), autoridad: texto(i.autoridad), codigo: texto(i.codigoInfraccion), direccion: texto(i.direccionComparendo), fecha: texto(i.fechaComparendo), notificacion: texto(i.fechaNotificacion), total: typeof i.total === "number" ? i.total : null });
const guardarLugar = (empresaId: number, numero: string, i: Infraccion) => { const direccion = texto(i.direccionComparendo); return direccion ? db().query("UPDATE cartera SET direccion = $3, direccion_at = now() WHERE empresa_id = $1 AND numero = $2", [empresaId, numero, direccion]) : Promise.resolve(null); };
const filaConductor = z.object({ placa: z.string().trim().max(10), tipo: z.enum(TIPOS_DOC_CONDUCTOR), documento: z.string().trim().regex(/^[A-Za-z0-9]{4,20}$/), nombre: z.string().trim().max(120).optional() });

export const sedeRouter = router({
  /** Si la radicación está disponible para esta cuenta, si hay sesión y el estado de la cuenta guardada de la empresa. */
  estado: empresaProcedure.query(async ({ ctx }) => {
    const disponible = habilitada(ctx.user);
    const s = disponible ? sesionDe(`${ctx.empresaId}:${ctx.user.id}`) ?? sesionDe(claveSistema(ctx.empresaId)) : null;
    const credencial = disponible ? await estadoCredencial(ctx.empresaId) : null;
    return { disponible, conectada: Boolean(s) || Boolean(credencial?.guardada && credencial.ingresoOk !== false), hasta: s ? new Date(s.hasta).toISOString() : null, usuario: s?.usuario ?? null, credencial,
      conductores: disponible ? await resumenConductores(ctx.empresaId) : null };
  }),
  abrir: procedimiento.mutation(({ ctx }) => abrirIngreso(ctx.clave).catch(propio)),
  otraImagen: procedimiento.mutation(({ ctx }) => otraImagen(ctx.clave).catch(propio)),
  ingresar: procedimiento.input(z.object({ usuario: z.string().trim().regex(/^[0-9]{5,12}$/, "El usuario es el NIT de la empresa, sin dígito de verificación."), clave: z.string().min(1).max(128), captcha: z.string().trim().min(3).max(12) })).mutation(async ({ ctx, input }) => {
    const { rows } = await db().query<{ nit: string }>("SELECT nit FROM empresas WHERE id = $1", [ctx.empresaId]);
    // La sesión debe ser de la misma empresa que se está viendo: así nadie radica con la cuenta de otra.
    if (rows[0]?.nit !== input.usuario) throw new TRPCError({ code: "BAD_REQUEST", message: "Entra con el NIT de la empresa que estás viendo, sin dígito de verificación." });
    const result = await ingresar(ctx.clave, input).catch(propio);
    await audit({ actorId: ctx.user.id, action: result.ok ? "sede.ingreso" : "sede.ingreso.rechazado", detail: { empresa: ctx.empresaId } });
    return result.ok ? { ok: true as const, hasta: new Date(result.sesion.hasta).toISOString() } : result;
  }),
  /** Cierra el ingreso que quedó abierto sin terminar; no toca una sesión ya establecida. */
  cancelar: procedimiento.mutation(async ({ ctx }) => { await cerrarIngreso(ctx.clave); return { ok: true }; }),
  salir: procedimiento.mutation(async ({ ctx }) => { olvidarSesion(ctx.clave); await cerrarIngreso(ctx.clave); return { ok: true }; }),

  /** Guarda cifrada la cuenta de la empresa; el ingreso de prueba corre en segundo plano y su resultado se ve en «estado». */
  guardarCuenta: procedimiento.input(z.object({ clave: z.string().min(4).max(128) })).mutation(async ({ ctx, input }) => {
    await guardarCredencial(ctx.empresaId, input.clave, ctx.user.id).catch(propio);
    return { ok: true };
  }),
  quitarCuenta: procedimiento.mutation(async ({ ctx }) => { await quitarCredencial(ctx.empresaId, ctx.user.id); return { ok: true }; }),

  /** Lo que la persona revisa antes de confirmar el lote. */
  lote: procedimiento.query(({ ctx }) => loteDe(ctx.empresaId)),
  /** Prepara ahora (en segundo plano) lo que la tarea nocturna prepararía. */
  prepararAhora: procedimiento.mutation(async ({ ctx }) => {
    if (estaPreparando(ctx.empresaId)) return { enCurso: true };
    await tokenPara(ctx);
    void prepararEmpresa(ctx.empresaId, { tope: 60 }).catch(error => console.warn("[sede] la preparación se detuvo:", (error as Error).name));
    await audit({ actorId: ctx.user.id, action: "sede.preparar_ahora", detail: { empresa: ctx.empresaId } });
    return { enCurso: true };
  }),
  /** Confirmación expresa de la declaración bajo juramento para el lote elegido. Lo radicado no se puede retirar. */
  confirmarLote: procedimiento.input(z.object({ numeros: z.array(numero).min(1).max(300), declaro: z.literal(true) })).mutation(async ({ ctx, input }) => {
    await tokenPara(ctx);
    return confirmarLote(ctx.empresaId, input.numeros, ctx.user.id);
  }),
  /** El conductor de una placa, escrito a mano: se recuerda (cifrado) para los próximos comparendos de esa placa. */
  conductor: procedimiento.input(filaConductor).mutation(async ({ ctx, input }) => {
    const ok = await recordarConductor(ctx.empresaId, input.placa, input, "manual", ctx.user.id);
    if (!ok) throw new TRPCError({ code: "BAD_REQUEST", message: "Revisa la placa y el documento del conductor." });
    await audit({ actorId: ctx.user.id, action: "traslado.conductor_guardado", detail: { empresa: ctx.empresaId, origen: "manual" } });
    return { ok: true };
  }),
  /** El archivo del banco con el conductor de cada placa, por tandas. */
  cargarConductores: procedimiento.input(z.object({ filas: z.array(filaConductor).min(1).max(1000) })).mutation(({ ctx, input }) => cargarConductores(ctx.empresaId, input.filas, ctx.user.id)),

  /** Lo que la sede fija para el trámite: días máximos para asumir y tope de comparendos por semestre, y los tipos de documento. */
  parametros: procedimiento.query(async ({ ctx }) => {
    const token = await tokenPara(ctx);
    const [dias, limite, tipos] = await Promise.all([sede.parametro(token, "TIEMPO_MAXIMO_ASUMIR_COMPARENDO_DIAS").catch(() => ""), sede.parametro(token, "LIMITE_NUMERO_COMPARENDO_SEMESTRAL").catch(() => ""), sede.tiposDocumento(token).catch(propio)]);
    return { diasMaximos: dias, limiteSemestral: limite, tipos: (Array.isArray(tipos) ? tipos : []).map(opcion).filter((item): item is { valor: string; nombre: string } => item !== null) };
  }),

  /** Todas las comprobaciones de la sede antes de radicar, sin radicar nada. */
  preparar: procedimiento.input(z.object({ numero }).merge(conductor)).mutation(async ({ ctx, input }) => {
    const token = await tokenPara(ctx);
    try {
      const infraccion = await sede.infraccion(token, input.numero);
      if (!infraccion) throw new SedeError("No se encontró el comparendo para el trámite.", 404);
      await guardarLugar(ctx.empresaId, input.numero, infraccion);
      const nuevo = { tipoDocumento: input.tipoDocumento, numeroDocumento: input.numeroDocumento };
      const [previa, persona] = await Promise.all([sede.solicitudDe(token, input.numero), sede.persona(token, nuevo)]);
      await sede.validar(token, infraccion, nuevo);
      const juramento = await sede.parametro(token, "PARAMETRO_GRAVEDAD_JURAMENTADA").catch(() => "");
      return { comparendo: resumen(infraccion), conductor: [persona.primerNombre, persona.segundoNombre, persona.primerApellido, persona.segundoApellido].filter(Boolean).join(" "), yaSolicitado: Array.isArray(previa) ? previa.length > 0 : Boolean(previa), juramento };
    } catch (error) { return propio(error); }
  }),

  /** Radica la solicitud en la sede. No tiene reversa: exige la confirmación expresa de quien la envía. */
  radicar: procedimiento.input(z.object({ numero, declaro: z.literal(true) }).merge(conductor)).mutation(async ({ ctx, input }) => {
    const token = await tokenPara(ctx);
    const propia = await db().query("SELECT 1 FROM cartera WHERE empresa_id = $1 AND numero = $2 AND electronico IS TRUE AND figura", [ctx.empresaId, input.numero]);
    if (!propia.rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese comparendo no es un comparendo de cámara pendiente de la empresa." });
    try {
      const infraccion = await sede.infraccion(token, input.numero);
      if (!infraccion) throw new SedeError("No se encontró el comparendo para el trámite.", 404);
      const nuevo = { tipoDocumento: input.tipoDocumento, numeroDocumento: input.numeroDocumento };
      await sede.declarar(token);
      await sede.validar(token, infraccion, nuevo);
      const solicitud = await sede.radicar(token, infraccion, nuevo);
      await db().query(
        `INSERT INTO traslados (empresa_id, numero, estado, via, nota, actualizado_por, carta_id) VALUES ($1, $2, 'solicitado', 'linea', $3, $4, (${ULTIMA_CARTA("$1", "$2")}))
         ON CONFLICT (empresa_id, numero) DO UPDATE SET estado = 'solicitado', via = 'linea', nota = excluded.nota, actualizado_por = excluded.actualizado_por, actualizado_at = now(),
           carta_id = coalesce(excluded.carta_id, traslados.carta_id)`,
        [ctx.empresaId, input.numero, `Solicitud ${solicitud || "radicada"}`.slice(0, 300), ctx.user.id]);
      await audit({ actorId: ctx.user.id, action: "sede.radicado", detail: { empresa: ctx.empresaId, comparendo: input.numero, solicitud } });
      // El documento escrito a mano se recuerda para los próximos comparendos de esa placa.
      const tipo = codigosDeSede(await sede.tiposDocumento(token).catch(() => [])).desdeSede.get(input.tipoDocumento);
      const placa = texto(infraccion.placaVehiculo);
      if (tipo && placa) await recordarConductor(ctx.empresaId, placa, { tipo, documento: input.numeroDocumento }, "manual", ctx.user.id).catch(() => false);
      return { solicitud };
    } catch (error) { return propio(error); }
  }),

  /** Trae de la sede el estado de cada solicitud en curso y lo refleja en el seguimiento. */
  sincronizar: procedimiento.mutation(async ({ ctx }) => {
    await tokenPara(ctx);
    return sincronizarEmpresa(ctx.empresaId, () => tokenPara(ctx), ctx.user.id).catch(propio);
  }),

  /** Trae de la sede el lugar de la infracción de los comparendos de cámara que aún no lo tienen, por tandas. */
  lugares: procedimiento.mutation(async ({ ctx }) => {
    await tokenPara(ctx);
    return lugaresEmpresa(ctx.empresaId, () => tokenPara(ctx), ctx.user.id).catch(propio);
  }),
});
