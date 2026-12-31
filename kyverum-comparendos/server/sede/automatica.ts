/**
 * Radicación automática del cambio de infractor (autorización del banco, 18/11/2026).
 *
 * - La empresa guarda una vez su cuenta de la sede electrónica; se guarda cifrada y el sistema entra solo, leyendo el
 *   código de la imagen. Si la sede rechaza la cuenta, no se reintenta hasta que la empresa la vuelva a guardar.
 * - El conductor de cada placa llega por archivo del banco o se escribe a mano y se recuerda; se guarda cifrado.
 * - Cada noche el sistema valida en la sede los comparendos con descuento que tienen conductor y los deja listos.
 * - Una persona de la empresa revisa el lote y confirma la declaración bajo juramento con un clic: solo entonces el
 *   sistema radica, en segundo plano, uno por uno. Lo radicado no se puede retirar.
 * - Cada noche trae el estado de las solicitudes en curso y el lugar de las infracciones.
 */
import { TIPOS_DOC_CONDUCTOR, type TipoDocConductor } from "@shared/conductoresPlaca";
import { cifradoConfigurado, cifrar, descifrar } from "../cifrado";
import { audit, db } from "../db";
import { capsolverConfigurado, resolverImagen } from "../impuestos/capsolver";
import { olvidarPuntos } from "../puntos";
import { ULTIMA_CARTA, trasladosDe } from "../traslados";
import { SedeError, estadoDeSolicitud, sede, type Infraccion, type NuevoInfractor, type Solicitud } from "./cliente";
import { IngresoError, esErrorDeCuenta, guardarSesion, ingresarSolo, olvidarSesion, sesionDe, type SesionSede } from "./sesion";

// La lista vive en shared/ para que las rutas la lean sin depender de este módulo (evita un ciclo de importación).
export const TIPOS_CONDUCTOR = TIPOS_DOC_CONDUCTOR;
export type TipoConductor = TipoDocConductor;
export type Conductor = { tipo: TipoConductor; documento: string; nombre: string };

const pausa = (ms: number) => new Promise(resolve => setTimeout(resolve, process.env.NODE_ENV === "test" ? 0 : ms));
export const texto = (value: unknown) => (typeof value === "string" ? value.trim().slice(0, 200) : value === null || value === undefined ? "" : String(value).slice(0, 200));
export const claveSistema = (empresaId: number) => `${empresaId}:sistema`;
const esSesion = (error: unknown) => error instanceof SedeError && (error.status === 401 || error.status === 403);
const caida = (error: unknown) => error instanceof SedeError && error.status === 0;

/** Una opción de la lista de tipos de documento de la sede, con el nombre que trae. */
export const opcion = (item: unknown) => {
  const o = (item ?? {}) as Record<string, unknown>;
  const valor = o.codigo ?? o.sigla ?? o.id ?? o.idTipoDocumento ?? o.tipoDocumento ?? o.valor, nombre = o.descripcion ?? o.nombre ?? o.texto ?? valor;
  return valor === undefined || valor === null ? null : { valor: String(valor), nombre: String(nombre) };
};
const PATRON_TIPO: Record<TipoConductor, RegExp> = { CC: /CIUDADAN/, CE: /EXTRANJER/, PPT: /PROTECCI|PERMISO/, PA: /PASAPORTE/, TI: /TARJETA DE IDENTIDAD/ };
const sinTildes = (value: string) => value.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase();
/** Del tipo de documento de la plataforma al código de la sede, por el nombre que la sede le da. */
export function codigosDeSede(lista: unknown): { haciaSede: Map<TipoConductor, string>; desdeSede: Map<string, TipoConductor> } {
  const haciaSede = new Map<TipoConductor, string>(), desdeSede = new Map<string, TipoConductor>();
  for (const item of Array.isArray(lista) ? lista : []) {
    const o = opcion(item);
    if (!o) continue;
    const tipo = TIPOS_CONDUCTOR.find(clave => PATRON_TIPO[clave].test(sinTildes(o.nombre)));
    if (tipo && !haciaSede.has(tipo)) { haciaSede.set(tipo, o.valor); desdeSede.set(o.valor, tipo); }
  }
  return { haciaSede, desdeSede };
}

// ---------------------------------------------------------------------------------------------------------------
// Credencial de la empresa y sesión del sistema

export type EstadoCredencial = { guardada: boolean; usuario: string | null; guardadaAt: string | null; ingresoAt: string | null; ingresoOk: boolean | null; ingresoError: string | null; cuentaRechazada: boolean; entrando: boolean; disponible: boolean };
const entrando = new Map<number, Promise<SesionSede>>();

export async function estadoCredencial(empresaId: number): Promise<EstadoCredencial> {
  const { rows: [c] } = await db().query<{ usuario: string; guardada_at: Date; ingreso_at: Date | null; ingreso_ok: boolean | null; ingreso_error: string | null }>(
    "SELECT usuario, guardada_at, ingreso_at, ingreso_ok, ingreso_error FROM sede_credenciales WHERE empresa_id = $1", [empresaId]);
  return {
    guardada: Boolean(c), usuario: c?.usuario ?? null, guardadaAt: c?.guardada_at.toISOString() ?? null, ingresoAt: c?.ingreso_at?.toISOString() ?? null, ingresoOk: c?.ingreso_ok ?? null,
    ingresoError: c?.ingreso_error ?? null, cuentaRechazada: c?.ingreso_ok === false && esErrorDeCuenta(c.ingreso_error ?? ""), entrando: entrando.has(empresaId), disponible: cifradoConfigurado() && capsolverConfigurado(),
  };
}

/** Guarda (cifrada) la cuenta de la empresa en la sede y prueba el ingreso en segundo plano. */
export async function guardarCredencial(empresaId: number, clave: string, actorId: number) {
  if (!cifradoConfigurado()) throw new IngresoError("No es posible guardar la cuenta en este momento.");
  const { rows: [empresa] } = await db().query<{ nit: string }>("SELECT nit FROM empresas WHERE id = $1", [empresaId]);
  if (!empresa) throw new IngresoError("No encontramos la empresa.");
  await db().query(
    `INSERT INTO sede_credenciales (empresa_id, usuario, clave, guardada_por) VALUES ($1, $2, $3, $4)
     ON CONFLICT (empresa_id) DO UPDATE SET usuario = excluded.usuario, clave = excluded.clave, guardada_por = excluded.guardada_por, guardada_at = now(), ingreso_at = NULL, ingreso_ok = NULL, ingreso_error = NULL`,
    [empresaId, empresa.nit, cifrar(clave), actorId]);
  olvidarSesion(claveSistema(empresaId));
  await audit({ actorId, action: "sede.credencial_guardada", detail: { empresa: empresaId } });
  void sesionSistema(empresaId).catch(() => undefined);
}

export async function quitarCredencial(empresaId: number, actorId: number) {
  await db().query("DELETE FROM sede_credenciales WHERE empresa_id = $1", [empresaId]);
  olvidarSesion(claveSistema(empresaId));
  await audit({ actorId, action: "sede.credencial_quitada", detail: { empresa: empresaId } });
}

/** La sesión del sistema para la empresa: la vigente o un ingreso nuevo con la cuenta guardada. Uno a la vez. */
export function sesionSistema(empresaId: number): Promise<SesionSede> {
  const vigente = sesionDe(claveSistema(empresaId));
  if (vigente) return Promise.resolve(vigente);
  const enCurso = entrando.get(empresaId);
  if (enCurso) return enCurso;
  const promesa = entrar(empresaId).finally(() => entrando.delete(empresaId));
  entrando.set(empresaId, promesa);
  return promesa;
}

/** Para las pruebas: deja una sesión del sistema como si hubiera entrado. */
export const fijarSesionSistema = (empresaId: number, sesion: SesionSede) => guardarSesion(claveSistema(empresaId), sesion);
export let resolverCodigo: (imagen: string) => Promise<string> = resolverImagen;
export let ingresoAutomatico: typeof ingresarSolo = ingresarSolo;
export function usarIngresoDePrueba(ingreso: typeof ingresarSolo) { ingresoAutomatico = ingreso; resolverCodigo = async () => "PRUEBA"; }

async function entrar(empresaId: number): Promise<SesionSede> {
  const { rows: [c] } = await db().query<{ usuario: string; clave: Buffer; ingreso_ok: boolean | null; ingreso_error: string | null }>(
    "SELECT usuario, clave, ingreso_ok, ingreso_error FROM sede_credenciales WHERE empresa_id = $1", [empresaId]);
  if (!c) throw new IngresoError("La empresa no ha guardado su cuenta de la sede electrónica.");
  // Una cuenta rechazada no se vuelve a probar sola: varios intentos fallidos podrían bloquearla.
  if (c.ingreso_ok === false && esErrorDeCuenta(c.ingreso_error ?? "")) throw new IngresoError("La sede rechazó la cuenta guardada. Vuelve a guardar la contraseña de la empresa.");
  if (!capsolverConfigurado() && ingresoAutomatico === ingresarSolo) throw new IngresoError("El ingreso automático no está disponible en este momento.");
  try {
    const sesion = await ingresoAutomatico(claveSistema(empresaId), { usuario: c.usuario, clave: descifrar(c.clave) ?? "" }, resolverCodigo);
    await db().query("UPDATE sede_credenciales SET ingreso_at = now(), ingreso_ok = true, ingreso_error = NULL WHERE empresa_id = $1", [empresaId]);
    return sesion;
  } catch (error) {
    const mensaje = (error instanceof IngresoError ? error.message : "No fue posible entrar a la sede electrónica.").replace(/\s+/g, " ").slice(0, 300);
    await db().query("UPDATE sede_credenciales SET ingreso_at = now(), ingreso_ok = false, ingreso_error = $2 WHERE empresa_id = $1", [empresaId, mensaje]);
    throw new IngresoError(mensaje);
  }
}

/** Repite una llamada a la sede con una sesión nueva si la anterior venció. */
async function conToken<T>(empresaId: number, llamada: (token: string) => Promise<T>): Promise<T> {
  try { return await llamada((await sesionSistema(empresaId)).token); } catch (error) {
    if (!esSesion(error)) throw error;
    olvidarSesion(claveSistema(empresaId));
    return llamada((await sesionSistema(empresaId)).token);
  }
}

// ---------------------------------------------------------------------------------------------------------------
// Conductor por placa

const placaLimpia = (placa: string) => placa.toUpperCase().replace(/[^A-Z0-9]/g, "");

export async function recordarConductor(empresaId: number, placa: string, conductor: { tipo: TipoConductor; documento: string; nombre?: string }, origen: "archivo" | "manual", actorId: number | null) {
  if (!cifradoConfigurado()) return false;
  const limpia = placaLimpia(placa);
  if (!/^[A-Z0-9]{5,7}$/.test(limpia) || !/^[A-Za-z0-9]{4,20}$/.test(conductor.documento)) return false;
  await db().query(
    `INSERT INTO traslado_conductores (empresa_id, placa, tipo, documento, nombre, origen, actualizado_por) VALUES ($1, $2, $3, $4, $5, $6, $7)
     ON CONFLICT (empresa_id, placa) DO UPDATE SET tipo = excluded.tipo, documento = excluded.documento, nombre = coalesce(excluded.nombre, traslado_conductores.nombre), origen = excluded.origen,
       actualizado_por = excluded.actualizado_por, actualizado_at = now()`,
    [empresaId, limpia, conductor.tipo, cifrar(conductor.documento.toUpperCase()), conductor.nombre ? cifrar(conductor.nombre.trim().slice(0, 120)) : null, origen, actorId]);
  return true;
}

/** Carga del archivo del banco: una fila por placa. Devuelve cuántas guardó y cuáles no pudo leer. */
export async function cargarConductores(empresaId: number, filas: { placa: string; tipo: TipoConductor; documento: string; nombre?: string }[], actorId: number) {
  let guardados = 0;
  const rechazadas: string[] = [];
  for (const fila of filas) {
    if (await recordarConductor(empresaId, fila.placa, fila, "archivo", actorId)) guardados += 1; else rechazadas.push(fila.placa);
  }
  await audit({ actorId, action: "traslado.conductores_cargados", detail: { empresa: empresaId, guardados, rechazadas: rechazadas.length } });
  return { guardados, rechazadas: rechazadas.slice(0, 20) };
}

/** Conductores de esas placas, descifrados. Se usan en el momento y no salen del servidor salvo el nombre al revisar el lote. */
async function conductoresDe(empresaId: number, placas: string[]): Promise<Map<string, Conductor>> {
  if (placas.length === 0) return new Map();
  const { rows } = await db().query<{ placa: string; tipo: TipoConductor; documento: Buffer; nombre: Buffer | null }>(
    "SELECT placa, tipo, documento, nombre FROM traslado_conductores WHERE empresa_id = $1 AND placa = ANY($2::text[])", [empresaId, placas]);
  return new Map(rows.map(row => [row.placa, { tipo: row.tipo, documento: descifrar(row.documento) ?? "", nombre: descifrar(row.nombre) ?? "" }]));
}

export async function resumenConductores(empresaId: number) {
  const { rows: [r] } = await db().query<{ n: string; archivo: string; ultima: Date | null }>(
    "SELECT count(*) AS n, count(*) FILTER (WHERE origen = 'archivo') AS archivo, max(actualizado_at) AS ultima FROM traslado_conductores WHERE empresa_id = $1", [empresaId]);
  return { placas: Number(r.n), porArchivo: Number(r.archivo), ultima: r.ultima?.toISOString() ?? null };
}

// ---------------------------------------------------------------------------------------------------------------
// Preparación, lote y cola de radicación

const guardarLugar = (empresaId: number, numero: string, i: Infraccion) => { const direccion = texto(i.direccionComparendo); return direccion ? db().query("UPDATE cartera SET direccion = $3, direccion_at = now() WHERE empresa_id = $1 AND numero = $2", [empresaId, numero, direccion]) : Promise.resolve(null); };
const yaSolicitado = (previa: unknown) => (Array.isArray(previa) ? previa.length > 0 : Boolean(previa));
const nombreDe = (p: { primerNombre?: string | null; segundoNombre?: string | null; primerApellido?: string | null; segundoApellido?: string | null }) =>
  [p.primerNombre, p.segundoNombre, p.primerApellido, p.segundoApellido].filter(Boolean).join(" ");

async function marcarPreparado(empresaId: number, numero: string, estado: "listo" | "rechazado" | "error", datos: { conductor?: string; motivo?: string | null; total?: number | null } = {}) {
  await db().query(
    `INSERT INTO traslado_preparados (empresa_id, numero, estado, conductor, motivo, total) VALUES ($1, $2, $3, $4, $5, $6)
     ON CONFLICT (empresa_id, numero) DO UPDATE SET estado = excluded.estado, conductor = excluded.conductor, motivo = excluded.motivo, total = excluded.total, preparado_at = now(),
       confirmado_por = NULL, confirmado_at = NULL
     WHERE traslado_preparados.estado NOT IN ('en_cola', 'radicando')`,
    [empresaId, numero, estado, datos.conductor ? cifrar(datos.conductor) : null, datos.motivo?.slice(0, 300) ?? null, datos.total ?? null]);
}

/** El comparendo ya tiene solicitud en la sede: queda en trámite en la plataforma y sale del lote. */
async function registrarSolicitado(empresaId: number, numero: string, nota: string, actorId: number | null) {
  await db().query(
    `INSERT INTO traslados (empresa_id, numero, estado, via, nota, actualizado_por, carta_id) VALUES ($1, $2, 'solicitado', 'linea', $3, $4, (${ULTIMA_CARTA("$1", "$2")}))
     ON CONFLICT (empresa_id, numero) DO UPDATE SET estado = 'solicitado', via = 'linea', nota = excluded.nota, actualizado_por = excluded.actualizado_por, actualizado_at = now(),
       carta_id = coalesce(excluded.carta_id, traslados.carta_id)`,
    [empresaId, numero, nota.slice(0, 300), actorId]);
  await db().query("DELETE FROM traslado_preparados WHERE empresa_id = $1 AND numero = $2", [empresaId, numero]);
}

const preparando = new Set<number>();
export const estaPreparando = (empresaId: number) => preparando.has(empresaId);

/**
 * Valida en la sede, sin radicar, los comparendos con descuento que tienen conductor, del más urgente al menos.
 * Lo que la sede acepta queda «listo» para el lote; lo que rechaza queda con su motivo.
 */
export async function prepararEmpresa(empresaId: number, { tope = 150 }: { tope?: number } = {}) {
  if (preparando.has(empresaId)) return { revisados: 0, listos: 0, rechazados: 0, sinConductor: 0, enCurso: true };
  preparando.add(empresaId);
  try {
    const candidatos = (await trasladosDe(empresaId)).filter(row => (row.vista === "con50" || row.vista === "con25") && !row.estado && /^[0-9]{20}$/.test(row.numero))
      .sort((a, b) => (a.e.dias ?? 999) - (b.e.dias ?? 999));
    // Lo que ya no es candidato (se registró, se pagó, perdió el descuento) sale del lote.
    await db().query("DELETE FROM traslado_preparados WHERE empresa_id = $1 AND estado IN ('listo', 'rechazado', 'error') AND NOT (numero = ANY($2::text[]))", [empresaId, candidatos.map(row => row.numero)]);
    const conductores = await conductoresDe(empresaId, [...new Set(candidatos.map(row => row.placa).filter((placa): placa is string => Boolean(placa)))]);
    const conConductor = candidatos.filter(row => row.placa && conductores.has(row.placa)).slice(0, tope);
    let listos = 0, rechazados = 0;
    if (conConductor.length === 0) return { revisados: 0, listos, rechazados, sinConductor: candidatos.length, enCurso: false };
    const { haciaSede } = codigosDeSede(await conToken(empresaId, token => sede.tiposDocumento(token)));
    for (const row of conConductor) {
      const c = conductores.get(row.placa!)!;
      const codigo = haciaSede.get(c.tipo);
      if (!codigo) { await marcarPreparado(empresaId, row.numero, "rechazado", { motivo: "La sede no recibe ese tipo de documento para el cambio de infractor." }); rechazados += 1; continue; }
      try {
        const infraccion = await conToken(empresaId, token => sede.infraccion(token, row.numero));
        if (!infraccion) throw new SedeError("No se encontró el comparendo para el trámite.", 404);
        await guardarLugar(empresaId, row.numero, infraccion);
        if (yaSolicitado(await conToken(empresaId, token => sede.solicitudDe(token, row.numero)))) { await registrarSolicitado(empresaId, row.numero, "Solicitud ya radicada en la sede", null); continue; }
        const nuevo: NuevoInfractor = { tipoDocumento: codigo, numeroDocumento: c.documento };
        const persona = await conToken(empresaId, token => sede.persona(token, nuevo));
        await conToken(empresaId, token => sede.validar(token, infraccion, nuevo));
        await marcarPreparado(empresaId, row.numero, "listo", { conductor: nombreDe(persona) || c.nombre || "Conductor registrado", total: typeof infraccion.total === "number" ? infraccion.total : null });
        listos += 1;
      } catch (error) {
        if (caida(error) || error instanceof IngresoError) throw error;
        await marcarPreparado(empresaId, row.numero, "rechazado", { motivo: error instanceof SedeError ? error.message : "La sede no validó este comparendo." });
        rechazados += 1;
      }
      await pausa(400);
    }
    olvidarPuntos();
    await audit({ actorId: null, action: "sede.preparado", detail: { empresa: empresaId, revisados: conConductor.length, listos, rechazados } });
    return { revisados: conConductor.length, listos, rechazados, sinConductor: candidatos.length - conConductor.length, enCurso: false };
  } finally { preparando.delete(empresaId); }
}

/** Lo que la persona revisa antes de confirmar: listos, en cola, rechazados y comparendos sin conductor. */
export async function loteDe(empresaId: number) {
  const { rows } = await db().query<{ numero: string; estado: string; conductor: Buffer | null; motivo: string | null; total: string | null; preparado_at: Date; confirmado_at: Date | null; placa: string | null; secretaria: string | null }>(
    `SELECT p.numero, p.estado, p.conductor, p.motivo, p.total, p.preparado_at, p.confirmado_at, k.placa, k.secretaria
     FROM traslado_preparados p LEFT JOIN cartera k ON k.empresa_id = p.empresa_id AND k.numero = p.numero WHERE p.empresa_id = $1 ORDER BY p.preparado_at`, [empresaId]);
  const candidatos = (await trasladosDe(empresaId)).filter(row => (row.vista === "con50" || row.vista === "con25") && !row.estado);
  const dias = new Map(candidatos.map(row => [row.numero, { dias: row.e.dias, tramo: row.e.tramo, conDescuento: row.conDescuento }]));
  const { rows: conocidas } = await db().query<{ placa: string }>("SELECT placa FROM traslado_conductores WHERE empresa_id = $1", [empresaId]);
  const conConductor = new Set(conocidas.map(row => row.placa));
  const preparados = new Set(rows.map(row => row.numero));
  const fila = (row: (typeof rows)[number]) => ({ numero: row.numero, placa: row.placa, secretaria: row.secretaria, motivo: row.motivo, total: row.total === null ? null : Number(row.total), ...(dias.get(row.numero) ?? { dias: null, tramo: null, conDescuento: null }) });
  const sinConductor = candidatos.filter(row => !preparados.has(row.numero) && (!row.placa || !conConductor.has(row.placa))).sort((a, b) => (a.e.dias ?? 999) - (b.e.dias ?? 999));
  return {
    listos: rows.filter(row => row.estado === "listo").map(row => ({ ...fila(row), conductor: descifrar(row.conductor) ?? "" })).sort((a, b) => (a.dias ?? 999) - (b.dias ?? 999)),
    enCola: rows.filter(row => row.estado === "en_cola" || row.estado === "radicando").map(fila),
    errores: rows.filter(row => row.estado === "error").map(fila),
    rechazados: rows.filter(row => row.estado === "rechazado").map(fila),
    sinConductor: { total: sinConductor.length, filas: sinConductor.slice(0, 50).map(row => ({ numero: row.numero, placa: row.placa, secretaria: row.secretaria, dias: row.e.dias, tramo: row.e.tramo })) },
    preparadoAt: rows.length ? rows.reduce((max, row) => (row.preparado_at > max ? row.preparado_at : max), rows[0].preparado_at).toISOString() : null,
    preparando: preparando.has(empresaId), radicando: procesando.has(empresaId),
  };
}

/** La persona confirma la declaración bajo juramento del lote elegido: pasa a la cola y se radica en segundo plano. */
export async function confirmarLote(empresaId: number, numeros: string[], actorId: number) {
  const { rowCount } = await db().query(
    "UPDATE traslado_preparados SET estado = 'en_cola', confirmado_por = $3, confirmado_at = now() WHERE empresa_id = $1 AND numero = ANY($2::text[]) AND estado = 'listo'",
    [empresaId, numeros, actorId]);
  await audit({ actorId, action: "sede.lote_confirmado", detail: { empresa: empresaId, comparendos: rowCount ?? 0 } });
  void procesarCola(empresaId).catch(error => console.warn("[sede] la cola se detuvo:", (error as Error).name, (error as Error).message));
  return { enCola: rowCount ?? 0 };
}

const procesando = new Set<number>();
/**
 * Radica uno por uno lo que está en cola. Toma cada fila con un bloqueo en la base, así que dos procesos no radican el
 * mismo comparendo; y antes de radicar pregunta a la sede si ya existe la solicitud, para no duplicarla tras un corte.
 */
export async function procesarCola(empresaId: number) {
  if (procesando.has(empresaId)) return { radicados: 0, errores: 0 };
  procesando.add(empresaId);
  let radicados = 0, errores = 0;
  try {
    // Una fila que quedó «radicando» por un corte vuelve a la cola: la consulta previa a la sede evita duplicarla.
    await db().query("UPDATE traslado_preparados SET estado = 'en_cola' WHERE empresa_id = $1 AND estado = 'radicando' AND confirmado_at < now() - interval '10 minutes'", [empresaId]);
    let tipos: ReturnType<typeof codigosDeSede> | null = null;
    for (;;) {
      const { rows: [item] } = await db().query<{ numero: string; confirmado_por: number | null; placa: string | null }>(
        `UPDATE traslado_preparados p SET estado = 'radicando' FROM (
           SELECT numero FROM traslado_preparados WHERE empresa_id = $1 AND estado = 'en_cola' ORDER BY confirmado_at, numero LIMIT 1 FOR UPDATE SKIP LOCKED) x
         WHERE p.empresa_id = $1 AND p.numero = x.numero
         RETURNING p.numero, p.confirmado_por, (SELECT k.placa FROM cartera k WHERE k.empresa_id = $1 AND k.numero = p.numero) AS placa`, [empresaId]);
      if (!item) break;
      try {
        tipos ??= codigosDeSede(await conToken(empresaId, token => sede.tiposDocumento(token)));
        const c = item.placa ? (await conductoresDe(empresaId, [item.placa])).get(item.placa) : undefined;
        const codigo = c ? tipos.haciaSede.get(c.tipo) : undefined;
        if (!c || !codigo) throw new SedeError("El comparendo ya no tiene conductor registrado.", 400);
        const infraccion = await conToken(empresaId, token => sede.infraccion(token, item.numero));
        if (!infraccion) throw new SedeError("No se encontró el comparendo para el trámite.", 404);
        if (yaSolicitado(await conToken(empresaId, token => sede.solicitudDe(token, item.numero)))) { await registrarSolicitado(empresaId, item.numero, "Solicitud ya radicada en la sede", item.confirmado_por); continue; }
        const nuevo: NuevoInfractor = { tipoDocumento: codigo, numeroDocumento: c.documento };
        await conToken(empresaId, token => sede.declarar(token));
        await conToken(empresaId, token => sede.validar(token, infraccion, nuevo));
        const solicitud = await conToken(empresaId, token => sede.radicar(token, infraccion, nuevo));
        await registrarSolicitado(empresaId, item.numero, `Solicitud ${solicitud || "radicada"}`, item.confirmado_por);
        await audit({ actorId: item.confirmado_por, action: "sede.radicado", detail: { empresa: empresaId, comparendo: item.numero, solicitud, lote: true } });
        radicados += 1;
      } catch (error) {
        if (caida(error) || error instanceof IngresoError) {
          // La sede no responde o no se pudo entrar: la fila vuelve a la cola y se retoma en la próxima vuelta.
          await db().query("UPDATE traslado_preparados SET estado = 'en_cola' WHERE empresa_id = $1 AND numero = $2", [empresaId, item.numero]);
          break;
        }
        await db().query("UPDATE traslado_preparados SET estado = 'error', motivo = $3 WHERE empresa_id = $1 AND numero = $2",
          [empresaId, item.numero, (error instanceof SedeError ? error.message : "No fue posible radicar este comparendo.").slice(0, 300)]);
        errores += 1;
      }
      await pausa(600);
    }
    return { radicados, errores };
  } finally { procesando.delete(empresaId); }
}

// ---------------------------------------------------------------------------------------------------------------
// Estados y lugares (los usan la pantalla y la tarea nocturna)

/** Trae de la sede el estado de cada solicitud en curso y lo refleja en el seguimiento, una a una y sin prisa. */
export async function sincronizarEmpresa(empresaId: number, token: () => Promise<string>, actorId: number | null) {
  const { rows } = await db().query<{ numero: string; estado: string }>(
    "SELECT t.numero, t.estado FROM traslados t JOIN cartera k ON k.empresa_id = t.empresa_id AND k.numero = t.numero WHERE t.empresa_id = $1 AND t.estado IN ('solicitado', 'aceptado') AND k.figura AND t.numero ~ '^[0-9]{20}$' ORDER BY t.actualizado_at LIMIT 150", [empresaId]);
  let actualizadas = 0, halladas = 0;
  const vistos = new Set<string>();
  try {
    for (const row of rows) {
      const dato = await sede.solicitudDe(await token(), row.numero);
      const item = (Array.isArray(dato) ? dato[0] : dato) as Solicitud | null | undefined;
      const estadoSede = texto(item?.estadoSolicitud ?? item?.estSolicitud), estado = estadoDeSolicitud(estadoSede);
      if (item) halladas += 1;
      if (estadoSede) vistos.add(estadoSede);
      if (estado && estado !== row.estado) {
        await db().query("UPDATE traslados SET estado = $3, nota = $4, actualizado_por = $5, actualizado_at = now() WHERE empresa_id = $1 AND numero = $2",
          [empresaId, row.numero, estado, `Solicitud ${texto(item?.idSolicitud ?? item?.nroSolicitud)}: ${estadoSede}`.slice(0, 300), actorId]);
        actualizadas += 1;
      }
      await pausa(350);
    }
  } catch (error) { if (actualizadas === 0 && halladas === 0) throw error; }
  await audit({ actorId, action: "sede.sincronizado", detail: { empresa: empresaId, solicitudes: rows.length, actualizadas } });
  return { solicitudes: rows.length, actualizadas, estados: [...vistos] };
}

/** Trae de la sede el lugar de la infracción de los comparendos de cámara pendientes que aún no lo tienen, por tandas. */
export async function lugaresEmpresa(empresaId: number, token: () => Promise<string>, actorId: number | null, tanda = 120) {
  const { rows } = await db().query<{ numero: string }>(
    "SELECT numero FROM cartera WHERE empresa_id = $1 AND electronico IS TRUE AND figura AND numero ~ '^[0-9]{20}$' AND direccion_at IS NULL ORDER BY fecha_comparendo DESC NULLS LAST LIMIT $2", [empresaId, tanda]);
  let guardados = 0, consultados = 0;
  for (const row of rows) {
    let direccion: string | null = null;
    try { direccion = texto((await sede.infraccion(await token(), row.numero))?.direccionComparendo) || null; } catch (error) {
      // Sesión vencida o sede caída: se detiene. Un rechazo del comparendo (no pendiente, no es de cámara) se anota como consultado.
      if (esSesion(error) || caida(error)) { if (consultados === 0) throw error; break; }
    }
    await db().query("UPDATE cartera SET direccion = coalesce($3, direccion), direccion_at = now() WHERE empresa_id = $1 AND numero = $2", [empresaId, row.numero, direccion]);
    consultados += 1;
    if (direccion) guardados += 1;
    await pausa(350);
  }
  olvidarPuntos();
  const faltan = await db().query<{ n: string }>("SELECT count(*) AS n FROM cartera WHERE empresa_id = $1 AND electronico IS TRUE AND figura AND numero ~ '^[0-9]{20}$' AND direccion_at IS NULL", [empresaId]);
  await audit({ actorId, action: "sede.lugares", detail: { empresa: empresaId, consultados, guardados } });
  return { consultados, guardados, faltan: Number(faltan.rows[0].n) };
}

/** La tarea nocturna de una empresa con cuenta guardada: estados, preparación del lote, cola pendiente y lugares. */
export async function rondaNocturna(empresaId: number) {
  const token = async () => (await sesionSistema(empresaId)).token;
  const estados = await sincronizarEmpresa(empresaId, token, null);
  const preparacion = await prepararEmpresa(empresaId);
  const cola = await procesarCola(empresaId);
  const lugares = await lugaresEmpresa(empresaId, token, null);
  return { estados, preparacion, cola, lugares };
}
