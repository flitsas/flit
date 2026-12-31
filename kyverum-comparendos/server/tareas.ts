/**
 * Para hoy: lo que la empresa tiene por hacer, ordenado por urgencia. Cada tarea sale de un conteo real y lleva a
 * la pantalla donde se resuelve; si no hay nada que hacer en un frente, esa tarea no aparece.
 */
import { argumentosDe } from "@shared/argumentos";
import { TERMINO_PETICION, correspondeInsistir, habilesEntre, sumarHabiles } from "@shared/habiles";
import { canManageUsers } from "@shared/roles";
import { REQUIERE_APROBACION } from "./aprobaciones";
import { CON_CONTACTO } from "./autoridades";
import { registro, sinAutorizacion } from "./camaras";
import { db } from "./db";
import { EN_COBRO, EN_PAGO, PAGO_PARCIAL } from "./empresas";
import { empresaProcedure, router } from "./trpc";
import { trasladosDe } from "./traslados";
import { DOCUMENTOS } from "./vencimientos";

const num = (value: string | number | null | undefined) => Number(value ?? 0);
const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
/** `valor` va siempre con su rótulo, para que no se confunda lo abonado con lo que falta por pagar. */
type Tarea = { clave: string; tono: "urgente" | "pendiente" | "aviso"; cifra: number; titulo: string; detalle: string; accion: string; href: string; valor?: number; valorRotulo?: string };

export type { Tarea };

/** Tareas de una empresa. `gestiona` dice si quien las ve puede completar los datos del firmante. */
export async function tareasDe(empresaId: number, gestiona: boolean): Promise<Tarea[]> {
    const id = [empresaId];
    const [conteos, enviadas, sinDocumento, empresa] = await Promise.all([
      db().query<Record<string, string>>(
        `SELECT (SELECT count(*) FROM peticiones WHERE empresa_id = $1 AND estado = 'generado') AS docs,
                (SELECT coalesce(sum(comparendos), 0) FROM peticiones WHERE empresa_id = $1 AND estado = 'generado') AS "docsComparendos",
                (SELECT count(*) FROM peticiones p LEFT JOIN autoridades a ON a.clave = clave_autoridad(p.secretaria)
                  WHERE p.empresa_id = $1 AND p.estado = 'generado' AND (a.id IS NULL OR NOT ${CON_CONTACTO})) AS "sinContacto",
                (SELECT count(*) FROM peticiones p JOIN empresas e ON e.id = p.empresa_id WHERE p.empresa_id = $1 AND p.estado = 'generado' AND ${REQUIERE_APROBACION}) AS "porAprobar",
                (SELECT count(*) FROM solicitudes_pago s WHERE s.empresa_id = $1 AND s.estado = 'pendiente') AS "pagosPorAprobar",
                (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = $1 AND ${DOCUMENTOS.vencidos}) AS "docsVencidos",
                (SELECT count(*) FROM conductores d WHERE d.empresa_id = $1 AND d.licencia_vence < (now() AT TIME ZONE 'America/Bogota')::date) AS "licencias",
                (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = $1 AND ${DOCUMENTOS.por_vencer}) AS "docsPorVencer",
                (SELECT count(*) FROM vehiculos v WHERE v.empresa_id = $1 AND ${DOCUMENTOS.otro_propietario}) AS "otroPropietario",
                (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${PAGO_PARCIAL}) AS parciales,
                (SELECT coalesce(sum(k.valor_infraccion - k.valor), 0) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${PAGO_PARCIAL}) AS abonado,
                (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${EN_COBRO}) AS cobro,
                (SELECT coalesce(sum(k.valor_pagar), 0) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${EN_COBRO}) AS "valorCobro",
                (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${EN_PAGO}) AS "enPago"`,
        id,
      ),
      db().query<{ dia: string; insistencia: string | null }>("SELECT to_char(p.enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS dia, (SELECT to_char(max(s.fecha), 'YYYY-MM-DD') FROM peticion_insistencias s WHERE s.peticion_id = p.id) AS insistencia FROM peticiones p WHERE p.empresa_id = $1 AND p.estado = 'enviado' AND p.respuesta_at IS NULL", id),
      db().query<{ secretaria: string | null; fecha: string | null; codigo: string | null; electronico: boolean | null; resolucion: string | null; fresolucion: string | null; coactivo: string | null; fcoactivo: string | null }>(
        `SELECT k.secretaria, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.codigo_infraccion AS codigo, k.electronico, k.numero_resolucion AS resolucion, to_char(k.fecha_resolucion, 'YYYY-MM-DD') AS fresolucion,
                k.nro_coactivo AS coactivo, to_char(k.fecha_coactivo, 'YYYY-MM-DD') AS fcoactivo
         FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND k.secretaria IS NOT NULL
           AND NOT EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero)
           AND NOT EXISTS (SELECT 1 FROM peticion_items i WHERE i.empresa_id = k.empresa_id AND i.numero = k.numero)`,
        id,
      ),
      db().query<{ peticionario: Record<string, string> | null }>("SELECT peticionario FROM empresas WHERE id = $1", id),
    ]);
    const c = conteos.rows[0];
    const hoy = hoyBogota();
    const ahora = new Date();
    const reg = await registro();
    // El término corre desde el envío o desde la última insistencia, como en la lista de Peticiones.
    const plazos = enviadas.rows.map(row => habilesEntre(hoy, sumarHabiles(row.insistencia && row.insistencia > row.dia ? row.insistencia : row.dia, TERMINO_PETICION)));
    // Una petición con insistencia reciente espera la respuesta: solo cuenta cuando también venció el nuevo término.
    const vencidas = enviadas.rows.filter(row => correspondeInsistir(row.dia, row.insistencia, hoy)).length;
    const porVencer = plazos.filter(dias => dias >= 0 && dias <= 3).length;
    const porGenerar = sinDocumento.rows.filter(row => argumentosDe({ fecha: row.fecha, codigo: row.codigo, electronico: row.electronico, resolucion: row.resolucion, fechaResolucion: row.fresolucion, coactivo: row.coactivo, fechaCoactivo: row.fcoactivo, autorizacion: sinAutorizacion(reg, { autoridad: row.secretaria, fecha: row.fecha, codigo: row.codigo, electronico: row.electronico }) }, ahora).length > 0).length;
    const traslados = await trasladosDe(empresaId, hoy);
    const con50 = traslados.filter(row => row.vista === "con50"), urgentes = con50.filter(row => (row.e.dias ?? 99) <= 3).length;
    const p = empresa.rows[0]?.peticionario ?? {};
    const firmante = Boolean(p.firmante && p.calidad && p.direccion && p.ciudad && p.correo);
    const plural = (n: number, uno: string, varios: string) => (n === 1 ? uno : varios);

    const tareas: Tarea[] = [];
    if (vencidas > 0) tareas.push({ clave: "vencidas", tono: "urgente", cifra: vencidas, titulo: plural(vencidas, "petición con el término vencido sin respuesta", "peticiones con el término vencido sin respuesta"), detalle: "Corresponde insistir: el escrito sale listo en PDF.", accion: "Insistir", href: "/peticiones?ver=enviado&plazo=vencidas" });
    if (num(c.cobro) > 0) tareas.push({ clave: "cobro", tono: "urgente", cifra: num(c.cobro), valorRotulo: "Por pagar:", valor: num(c.valorCobro), titulo: plural(num(c.cobro), "comparendo en cobro coactivo", "comparendos en cobro coactivo"), detalle: "Tienen riesgo de embargo.", accion: "Ver", href: "/flota?ver=cobro" });
    if (num(c.docsVencidos) > 0) tareas.push({ clave: "docsVencidos", tono: "urgente", cifra: num(c.docsVencidos), titulo: plural(num(c.docsVencidos), "vehículo con el seguro obligatorio o la revisión técnico-mecánica vencidos", "vehículos con el seguro obligatorio o la revisión técnico-mecánica vencidos"), detalle: "Circular así genera comparendo e inmovilización.", accion: "Ver", href: "/flota?ver=vehiculos&doc=vencidos" });
    if (num(c.licencias) > 0) tareas.push({ clave: "licencias", tono: "urgente", cifra: num(c.licencias), titulo: plural(num(c.licencias), "conductor con la licencia de conducción vencida", "conductores con la licencia de conducción vencida"), detalle: "Conducir con la licencia vencida es una infracción de tránsito.", accion: "Ver", href: "/conductores?ver=vencida" });
    if (porVencer > 0) tareas.push({ clave: "porVencer", tono: "aviso", cifra: porVencer, titulo: plural(porVencer, "petición vence en tres días hábiles o menos", "peticiones vencen en tres días hábiles o menos"), detalle: "Si llega la respuesta, regístrala.", accion: "Ver", href: "/peticiones?ver=enviado&plazo=por_vencer" });
    if (gestiona && !firmante && (num(c.docs) > 0 || porGenerar > 0)) tareas.push({ clave: "firmante", tono: "pendiente", cifra: num(c.docs) || porGenerar, titulo: num(c.docs) > 0 ? plural(num(c.docs), "documento espera los datos de quien firma", "documentos esperan los datos de quien firma") : plural(porGenerar, "documento por generar saldría sin los datos de quien firma", "documentos por generar saldrían sin los datos de quien firma"), detalle: "Sin ellos los documentos salen con los espacios en blanco.", accion: "Completar", href: "/peticiones" });
    const porAprobar = num(c.porAprobar) + num(c.pagosPorAprobar);
    if (gestiona && porAprobar > 0) tareas.push({ clave: "aprobar", tono: "pendiente", cifra: porAprobar, titulo: plural(porAprobar, "decisión espera tu aprobación", "decisiones esperan aprobación"), detalle: [num(c.porAprobar) ? `${num(c.porAprobar)} de envío de documentos` : "", num(c.pagosPorAprobar) ? `${num(c.pagosPorAprobar)} de pago` : ""].filter(Boolean).join(" y ") + ".", accion: "Aprobar", href: "/aprobaciones" });
    if (con50.length > 0) tareas.push({ clave: "traslado", tono: urgentes > 0 ? "pendiente" : "aviso", cifra: con50.length, valorRotulo: "Ahorro posible con el descuento:", valor: con50.reduce((sum, row) => sum + (row.sancion - row.conDescuento), 0), titulo: plural(con50.length, "comparendo de cámara aún tiene el 50 % de descuento", "comparendos de cámara aún tienen el 50 % de descuento"), detalle: `El conductor puede asumirlos y pagar la mitad${urgentes > 0 ? `; a ${urgentes} les quedan tres días hábiles o menos` : ""}.`, accion: "Trasladar", href: "/cambio-de-infractor" });
    if (num(c.docs) > 0) tareas.push({ clave: "docs", tono: "pendiente", cifra: num(c.docs), titulo: plural(num(c.docs), "derecho de petición generado, por enviar", "derechos de petición generados, por enviar"), detalle: `Cubren ${num(c.docsComparendos).toLocaleString("es-CO")} comparendos.`, accion: "Enviar", href: "/peticiones?ver=generado" });
    if (num(c.sinContacto) > 0) tareas.push({ clave: "sinContacto", tono: "pendiente", cifra: num(c.sinContacto), titulo: plural(num(c.sinContacto), "documento va para una autoridad sin canal para peticiones", "documentos van para autoridades sin canal para peticiones"), detalle: "Hay que registrar el correo o la ventanilla a donde se envían.", accion: "Completar", href: "/secretarias?ver=sin_contacto_con_documentos" });
    if (porGenerar > 0) tareas.push({ clave: "porGenerar", tono: "pendiente", cifra: porGenerar, titulo: plural(porGenerar, "comparendo nuevo sin derecho de petición", "comparendos nuevos sin derecho de petición"), detalle: "Ya tienen argumentos aplicables.", accion: "Generar", href: "/peticiones" });
    if (num(c.docsPorVencer) > 0) tareas.push({ clave: "docsPorVencer", tono: "aviso", cifra: num(c.docsPorVencer), titulo: plural(num(c.docsPorVencer), "vehículo con un documento que vence en 30 días o menos", "vehículos con un documento que vence en 30 días o menos"), detalle: "Seguro obligatorio o revisión técnico-mecánica.", accion: "Ver", href: "/flota?ver=vehiculos&doc=por_vencer" });
    if (num(c.otroPropietario) > 0) tareas.push({ clave: "otroPropietario", tono: "aviso", cifra: num(c.otroPropietario), titulo: plural(num(c.otroPropietario), "vehículo de la flota ya no figura a nombre de la empresa", "vehículos de la flota ya no figuran a nombre de la empresa"), detalle: "Conviene revisarlos y quitarlos de la flota si se vendieron.", accion: "Ver", href: "/flota?ver=vehiculos&doc=otro_propietario" });
    if (num(c.parciales) > 0) tareas.push({ clave: "parciales", tono: "aviso", cifra: num(c.parciales), valorRotulo: "Ya abonado:", valor: num(c.abonado), titulo: plural(num(c.parciales), "comparendo con pago parcial ya registrado", "comparendos con pago parcial ya registrado"), detalle: "Se sigue cobrando el saldo, que se ve en la flota: son casos para reclamar.", accion: "Revisar", href: "/flota?ver=pago_parcial" });
    if (num(c.enPago) > 0) tareas.push({ clave: "enPago", tono: "aviso", cifra: num(c.enPago), titulo: plural(num(c.enPago), "comparendo con liquidación o pago en curso", "comparendos con liquidación o pago en curso"), detalle: "Alguien inició su pago.", accion: "Ver", href: "/flota?ver=en_pago" });
    // Una cuenta de consulta ve los frentes, pero no se le ofrece una acción que no puede hacer: solo mirar.
    if (!gestiona) return tareas.map(item => (["Insistir", "Enviar", "Generar", "Completar", "Trasladar", "Aprobar"].includes(item.accion) ? { ...item, accion: "Ver" } : item));
    return tareas;
}

export const tareasRouter = router({
  lista: empresaProcedure.query(({ ctx }) => tareasDe(ctx.empresaId, canManageUsers(ctx.user.role))),
});
