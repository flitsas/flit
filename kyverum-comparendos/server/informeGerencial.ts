/**
 * Informe gerencial en PDF: la misma información de la pantalla de Estadísticas, lista para presentar. Las cifras
 * salen de la misma consulta que alimenta la pantalla, así el informe y la plataforma nunca difieren.
 */
import type { Express, Request, Response } from "express";
import { cover, finish, heading as titulo, money, need, number, open, paragraph, percent, table, tiles, type Doc } from "./informes";
import { appRouter } from "./routers";
import { createContext } from "./trpc";

const MESES = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
const mes = (clave: string) => `${MESES[Number(clave.slice(5, 7)) - 1]} de ${clave.slice(0, 4)}`;
const ANTIGUEDAD: Record<string, string> = { d30: "Menos de 30 días", m6: "De 1 a 6 meses", a1: "De 6 a 12 meses", a3: "De 1 a 3 años", mas: "Más de 3 años", sin_fecha: "Sin fecha" };
const plural = (n: number, uno: string, varios: string) => `${number(n)} ${n === 1 ? uno : varios}`;

type Api = ReturnType<typeof appRouter.createCaller>;
/** Un título nunca queda solo al pie de la hoja: se pide espacio para él y las primeras filas. */
const heading = (doc: Doc, eyebrow: string, title: string) => { need(doc, 150); titulo(doc, eyebrow, title); };

export async function gerencialPdf(api: Api, res: Response) {
  const [data, me, historial] = await Promise.all([api.estadisticas.resumen(), api.auth.me(), api.pagos.historial()]);
  const t = data.totales, g = data.gestion, c = data.concentracion, r = data.respuestas;
  const empresa = me?.empresa?.nombre ?? "La empresa";

  const doc = open("Informe gerencial de comparendos");
  cover(doc, "Informe gerencial", empresa,
    `${plural(t.pendientes, "comparendo pendiente", "comparendos pendientes")} por ${money(t.valor)} en ${plural(t.placas, "vehículo", "vehículos")}. En los últimos 30 días ocurrieron ${plural(t.nuevos, "infracción nueva", "infracciones nuevas")} y ${number(t.salidos)} dejaron de estar pendientes.`,
    { text: `Ahorro ${money(g.ahorro)}`, ok: true });

  tiles(doc, [
    { label: "Por pagar", value: money(t.valor), tone: "run", note: `${number(t.pendientes)} comparendos` },
    { label: "Promedio por vehículo", value: money(t.placas ? t.valor / t.placas : 0), note: `${number(t.placas)} vehículos` },
    { label: "En cobro coactivo", value: number(t.cobro), tone: t.cobro ? "run" : undefined, note: money(t.valorCobro) },
    { label: "Ahorro logrado", value: money(g.ahorro), tone: "ok", note: `${number(g.exitosos)} ${g.exitosos === 1 ? "exitoso confirmado" : "exitosos confirmados"}` },
  ]);
  tiles(doc, [
    { label: "Últimos 30 días", value: number(t.nuevos), note: money(t.valorNuevos) },
    { label: "Detectados por cámara", value: percent(t.camara, t.conTipo), note: `${number(t.camara)} de ${number(t.conTipo)}` },
    { label: "Seguro y revisión vencidos", value: number(t.evitables), note: money(t.valorEvitables) },
    { label: "Reincidentes", value: number(c.reincidentes), note: "Con tres o más" },
  ]);

  heading(doc, "Hallazgos", "Lo más importante de la situación");
  const top = data.autoridades[0];
  const hallazgos = [
    top && `${top.clave} concentra el ${percent(top.valor, t.valor)} de la deuda: ${money(top.valor)} en ${plural(top.total, "comparendo", "comparendos")}.`,
    c.placas >= 10 && `El 10 % de los vehículos concentra el ${percent(c.decil, c.total)} del valor; ${plural(c.reincidentes, "vehículo acumula", "vehículos acumulan")} tres o más comparendos.`,
    t.cobro > 0 && `${plural(t.cobro, "comparendo está", "comparendos están")} en cobro coactivo, por ${money(t.valorCobro)}, con riesgo de embargo.`,
    t.evitables > 0 && `${plural(t.evitables, "comparendo corresponde", "comparendos corresponden")} a seguro obligatorio o revisión técnico-mecánica vencidos (${money(t.valorEvitables)}): son los que se evitan con control de vencimientos.`,
    data.vencimientos.length > 0 && `En ${mes(data.vencimientos[0].mes)} cumplen plazo ${plural(data.vencimientos.filter(item => item.mes === data.vencimientos[0].mes).reduce((sum, item) => sum + item.total, 0), "comparendo", "comparendos")}: al cumplir uno o tres años se puede alegar caducidad o prescripción.`,
    `De los ${number(g.sinGestion + g.pendGenerados + g.pendSeguimiento)} pendientes, ${number(g.sinGestion)} no tienen derecho de petición, ${number(g.pendGenerados)} tienen documento por enviar y ${number(g.pendSeguimiento)} están en seguimiento con derecho de petición enviado.`,
  ].filter((item): item is string => typeof item === "string");
  hallazgos.forEach((texto, index) => paragraph(doc, `${index + 1}. ${texto}`));

  heading(doc, "Antigüedad", "Hace cuánto ocurrió la infracción");
  table(doc, [{ title: "Edad de la infracción", width: 0.4 }, { title: "Comparendos", width: 0.2, right: true }, { title: "Por pagar", width: 0.24, right: true }, { title: "Del valor", width: 0.16, right: true }],
    data.antiguedad.map(item => [ANTIGUEDAD[item.clave], number(item.total), money(item.valor), percent(item.valor, t.valor)]));

  if (data.vencimientos.length > 0) {
    heading(doc, "Calendario legal", "Lo que cumple plazo en los próximos seis meses");
    const meses = [...new Set(data.vencimientos.map(item => item.mes))];
    table(doc, [{ title: "Mes", width: 0.34 }, { title: "Un año sin decisión", width: 0.22, right: true }, { title: "Tres años sin mandamiento", width: 0.24, right: true }, { title: "Valor", width: 0.2, right: true }],
      meses.map(clave => {
        const cad = data.vencimientos.find(item => item.mes === clave && item.tipo === "caducidad"), pre = data.vencimientos.find(item => item.mes === clave && item.tipo === "prescripcion");
        return [mes(clave), number(cad?.total ?? 0), number(pre?.total ?? 0), money((cad?.valor ?? 0) + (pre?.valor ?? 0))];
      }));
  }

  doc.addPage();
  heading(doc, "Dónde", "Autoridades de tránsito con más deuda");
  table(doc, [{ title: "Autoridad", width: 0.44 }, { title: "Comparendos", width: 0.18, right: true }, { title: "Por pagar", width: 0.22, right: true }, { title: "Del valor", width: 0.16, right: true }],
    data.autoridades.map(item => [item.clave, number(item.total), money(item.valor), percent(item.valor, t.valor)]));

  heading(doc, "Por qué", "Infracciones más costosas");
  table(doc, [{ title: "Infracción", width: 0.6 }, { title: "Comparendos", width: 0.18, right: true }, { title: "Por pagar", width: 0.22, right: true }],
    data.codigos.map(item => [`${item.clave}${item.descripcion ? `. ${item.descripcion.split(/\.\s/)[0].replace(/\.$/, "")}` : ""}`, number(item.total), money(item.valor)]));

  heading(doc, "Quién", "Vehículos con más deuda");
  table(doc, [{ title: "Placa", width: 0.24 }, { title: "Comparendos", width: 0.2, right: true }, { title: "Autoridades", width: 0.2, right: true }, { title: "Por pagar", width: 0.36, right: true }],
    data.placas.map(item => [item.clave, number(item.total), number(item.autoridades), money(item.valor)]));

  doc.addPage();
  heading(doc, "Gestión jurídica", "En qué etapa está cada comparendo");
  table(doc, [{ title: "Etapa", width: 0.6 }, { title: "Comparendos", width: 0.4, right: true }], [
    ["Pendientes sin derecho de petición", number(g.sinGestion)],
    [`Pendientes con documento generado, por enviar (${plural(g.docsGenerados, "documento", "documentos")})`, number(g.pendGenerados)],
    ["Pendientes con derecho de petición enviado", number(g.pendSeguimiento)],
    ["Con derecho de petición enviado, en total (pendientes y resueltos)", number(g.seguimiento)],
    [`Exitosos confirmados (${percent(g.exitosos, g.seguimiento)} de los enviados)`, number(g.exitosos)],
    ...(g.porConfirmar > 0 ? [["Exitosos por confirmar (dejaron de figurar; falta verificar el pago o la vía)", number(g.porConfirmar)]] : []),
    ["Pagados", number(g.pagados)],
  ]);
  if (r.enviadas > 0) paragraph(doc, `De ${plural(r.enviadas, "derecho de petición enviado", "derechos de petición enviados")} desde la plataforma, ${plural(r.respondidas, "tiene", "tienen")} respuesta (${number(r.aTiempo)} dentro del término) y ${plural(r.vencidas, "tiene", "tienen")} el término vencido sin respuesta.`);

  if (data.argumentos.length > 0) {
    heading(doc, "Argumentos", "Qué se alega en los documentos");
    table(doc, [{ title: "Argumento", width: 0.5 }, { title: "Comparendos", width: 0.22, right: true }, { title: "Valor", width: 0.28, right: true }],
      data.argumentos.map(item => [`${item.letra}. ${item.corto}`, number(item.total), money(item.valor)]));
  }
  if (data.exito.length > 0) {
    heading(doc, "Resultado", "Éxito del derecho de petición por autoridad");
    table(doc, [{ title: "Autoridad", width: 0.36 }, { title: "Enviados", width: 0.16, right: true }, { title: "Exitosos", width: 0.16, right: true }, { title: "Éxito", width: 0.14, right: true }, { title: "Días al resultado", width: 0.18, right: true }],
      data.exito.map(item => [item.nombre, number(item.enviados), number(item.exitosos), percent(item.exitosos, item.enviados), item.dias === null ? "" : number(item.dias)]));
  }
  if (historial.porAnio.length > 0) {
    heading(doc, "Pagos", "Comparendos pagados con descuento por curso, por año");
    table(doc, [{ title: "Año", width: 0.5 }, { title: "Comparendos pagados", width: 0.5, right: true }], historial.porAnio.map(item => [item.anio, number(item.total)]));
  }

  finish(doc, res, "informe-gerencial-comparendos.pdf", "Informe gerencial", me?.empresa);
}

export function registerInformeGerencial(app: Express) {
  app.get("/api/informes/gerencial.pdf", async (req: Request, res: Response) => {
    try {
      const ctx = await createContext({ req, res } as never);
      if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para descargar el informe."); return; }
      await gerencialPdf(appRouter.createCaller(ctx), res);
    } catch (error) {
      console.warn("[informes] no se generó el gerencial:", (error as Error).name ?? "error");
      if (!res.headersSent) res.status(500).type("text").send("No fue posible generar el informe.");
    }
  });
}
