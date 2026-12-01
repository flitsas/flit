/**
 * Conector del impuesto vehicular de Norte de Santander (Gobernación, Secretaría de Hacienda). Consulta solo por placa,
 * sin captcha ni documento. Flujo verificado el 2026-11-13 con PQR744 y PQR646:
 * POST Consultar_Pagos.aspx/ObtenerPagos {placa} → `d.Pagos[]` con Recibo, Fecha (/Date(ms)/), Vigencia, Pago,
 * Descuento, Banco, Facturado, Pagado, Avaluo y ValorImpuestoPagado; `d.Response` trae el motivo cuando no hay pagos
 * («…NO SE ENCUENTRA REGISTRADA EN EL PARQUE AUTOMOTOR»). El estado de cada vigencia se arma como en la propia página:
 * recibo «SIN LIQUIDAR» o «SIN PAGAR», o nada pagado → debe; facturado mayor que lo pagado → abonado (debe el resto).
 */
import type { VigenciaPortal } from "@shared/impuestos";
import { digitoVerificacion } from "../simit";
import { fechaAntioquia, type DatosVehiculo } from "./antioquia";
import { pdfEstadoCuentaDepartamento } from "./certificadoPdf";

const URL_PAGOS = "https://vehiculos.nortedesantander.gov.co/Consultar_Pagos.aspx/ObtenerPagos";
const URL_PYS = "https://vehiculos.nortedesantander.gov.co/certificados-pys.aspx";
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

type Pago = { Recibo?: string; Fecha?: string; Vigencia?: string | number; Pago?: number; Facturado?: number; Pagado?: number; Avaluo?: number; ValorImpuestoPagado?: number };
type Respuesta = { d?: { Response?: string; Pagos?: Pago[] } };

const numero = (v: unknown) => (typeof v === "number" && Number.isFinite(v) ? v : 0);
const fecha = (v: unknown) => { const m = /Date\((\d+)\)/.exec(String(v ?? "")); return m ? fechaAntioquia(Number(m[1])) : null; };

/** Convierte los pagos del portal en vigencias. */
export function leerPagos(pagos: Pago[]): VigenciaPortal[] {
  const por = new Map<number, Pago[]>();
  for (const p of pagos) {
    const vigencia = Number(p.Vigencia);
    if (!Number.isInteger(vigencia) || vigencia < 1990) continue;
    por.set(vigencia, [...(por.get(vigencia) ?? []), p]);
  }
  return [...por].map(([vigencia, filas]): VigenciaPortal => {
    const sinPagar = filas.some(f => /SIN (LIQUIDAR|PAGAR)/i.test(f.Recibo ?? ""));
    const recibos = filas.filter(f => !/SIN (LIQUIDAR|PAGAR)/i.test(f.Recibo ?? ""));
    const facturado = numero(filas[0].Facturado), pagado = numero(filas[0].Pagado), entregado = recibos.reduce((s, f) => s + numero(f.Pago), 0);
    const ultimo = recibos.map(f => ({ f, dia: fecha(f.Fecha) })).sort((a, b) => (b.dia ?? "").localeCompare(a.dia ?? ""))[0];
    const debe = sinPagar || pagado === 0 ? (facturado > 0 ? facturado : null) : facturado > pagado ? facturado - pagado : 0;
    return {
      vigencia, valor: debe, estado: debe === 0 ? "al_dia" : "en_mora", vence: null,
      fechaPago: ultimo?.dia ?? null, valorPagado: entregado || null, avaluo: numero(filas[0].Avaluo) || null,
      formulario: ultimo?.f.Recibo ? String(ultimo.f.Recibo) : null, proceso: null,
    };
  }).sort((a, b) => b.vigencia - a.vigencia);
}

/** Descarga el PDF oficial de Estado de Cuenta / Paz y Salvo de Norte de Santander (`certificados-pys.aspx`). */
async function descargarCertificadoNorte(placa: string, documento: string, tipo = "N"): Promise<Buffer | undefined> {
  const candidatos = tipo === "N" ? [`${documento}${digitoVerificacion(documento)}`, documento] : [documento];
  for (const doc of candidatos) {
    try {
      const g = await fetch(URL_PYS, { headers: { "user-agent": UA }, signal: AbortSignal.timeout(20_000) });
      if (!g.ok) return undefined;
      let cookie = (g.headers.getSetCookie?.() ?? []).map(c => c.split(";")[0]).join("; ");
      let html = await g.text();
      let vs = html.match(/id="__VIEWSTATE" value="([^"]+)"/)?.[1] ?? "";
      let vsg = html.match(/id="__VIEWSTATEGENERATOR" value="([^"]+)"/)?.[1] ?? "";
      let ev = html.match(/id="__EVENTVALIDATION" value="([^"]+)"/)?.[1] ?? "";
      if (!vs || !ev) return undefined;

      const p1 = await fetch(URL_PYS, {
        method: "POST",
        headers: { "user-agent": UA, cookie, "content-type": "application/x-www-form-urlencoded", referer: URL_PYS },
        body: new URLSearchParams({
          __EVENTTARGET: "ctl00$ContentPlaceHolder1$TxtRecibo",
          __EVENTARGUMENT: "",
          __LASTFOCUS: "",
          __VIEWSTATE: vs,
          __VIEWSTATEGENERATOR: vsg,
          __EVENTVALIDATION: ev,
          "ctl00$client": "vehiculos.nortedesantander.gov.co",
          "ctl00$ContentPlaceHolder1$TxtRecibo": placa,
          "ctl00$ContentPlaceHolder1$txtCedula": "",
        }).toString(),
        signal: AbortSignal.timeout(20_000),
      });
      const c1 = (p1.headers.getSetCookie?.() ?? []).map(c => c.split(";")[0]).join("; ");
      if (c1) cookie = c1;
      html = await p1.text();
      vs = html.match(/id="__VIEWSTATE" value="([^"]+)"/)?.[1] ?? vs;
      vsg = html.match(/id="__VIEWSTATEGENERATOR" value="([^"]+)"/)?.[1] ?? vsg;
      ev = html.match(/id="__EVENTVALIDATION" value="([^"]+)"/)?.[1] ?? ev;

      const p2 = await fetch(URL_PYS, {
        method: "POST",
        headers: { "user-agent": UA, cookie, "content-type": "application/x-www-form-urlencoded", referer: URL_PYS },
        body: new URLSearchParams({
          __EVENTTARGET: "ctl00$ContentPlaceHolder1$LinkGenerarPYS",
          __EVENTARGUMENT: "",
          __LASTFOCUS: "",
          __VIEWSTATE: vs,
          __VIEWSTATEGENERATOR: vsg,
          __EVENTVALIDATION: ev,
          "ctl00$client": "vehiculos.nortedesantander.gov.co",
          "ctl00$ContentPlaceHolder1$TxtRecibo": placa,
          "ctl00$ContentPlaceHolder1$txtCedula": doc,
        }).toString(),
        signal: AbortSignal.timeout(25_000),
      });
      const buf = Buffer.from(await p2.arrayBuffer());
      if (p2.ok && buf.subarray(0, 5).toString() === "%PDF-") return buf;
    } catch {
      return undefined;
    }
  }
  return undefined;
}

/** Consulta una placa. `vigencias` vacío = el portal no tiene el vehículo o no registra pagos ni deudas. */
export async function consultarNorteDeSantander(placa: string, documento?: string, datos?: DatosVehiculo, tipo = "N"): Promise<{ vigencias: VigenciaPortal[]; certificadoPdf?: Buffer }> {
  const res = await fetch(URL_PAGOS, {
    method: "POST",
    headers: { "content-type": "application/json;charset=UTF-8", "user-agent": UA, referer: "https://vehiculos.nortedesantander.gov.co/Consultar_Pagos.aspx" },
    body: JSON.stringify({ placa }),
    signal: AbortSignal.timeout(30_000),
  });
  if (!res.ok) throw new Error(`Norte de Santander respondió ${res.status}`);
  const data = (await res.json().catch(() => null)) as Respuesta | null;
  if (!data?.d || !Array.isArray(data.d.Pagos)) throw new Error("Norte de Santander: respuesta sin la lista de pagos");
  const vigencias = leerPagos(data.d.Pagos);
  let certificadoPdf: Buffer | undefined;
  if (vigencias.length > 0 && vigencias.every(v => v.estado === "al_dia")) {
    if (documento) certificadoPdf = await descargarCertificadoNorte(placa, documento, tipo);
    if (!certificadoPdf) {
      certificadoPdf = await pdfEstadoCuentaDepartamento({
        departamento: "NORTE DE SANTANDER",
        entidad: "Gobernación de Norte de Santander — Secretaría de Hacienda Departamental",
        portalUrl: "https://vehiculos.nortedesantander.gov.co/Consultar_Pagos.aspx",
        placa,
        propietario: datos?.propietario,
        documento,
        modelo: datos?.modelo,
        organismo: datos?.organismo,
        colorPrimario: "#8b1e24",
        vigencias,
      }).catch(() => undefined);
    }
  }
  return { vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
}
