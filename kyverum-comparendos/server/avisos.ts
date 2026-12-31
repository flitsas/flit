/**
 * Avisos al sistema de la empresa: cuando aparece un comparendo, deja de estar pendiente, o un derecho de petición
 * se envía o recibe respuesta, la plataforma lo entrega firmado a la dirección que la empresa registró.
 * No hay cola aparte: cada destino guarda hasta dónde se le avisó, y lo ocurrido después es lo que falta entregar.
 */
import crypto from "node:crypto";
import dns from "node:dns/promises";
import https from "node:https";
import net from "node:net";
import { db } from "./db";

export type Evento = { tipo: "comparendo.nuevo" | "comparendo.resuelto" | "peticion.enviada" | "peticion.respondida"; ocurrido: string; datos: Record<string, string | number | null> };
const LOTE = 200;
/** Fallos seguidos tras los cuales el destino se desactiva solo. */
const TOPE_FALLOS = 30;

const privadas = new net.BlockList();
for (const [red, bits] of [["0.0.0.0", 8], ["10.0.0.0", 8], ["100.64.0.0", 10], ["127.0.0.0", 8], ["169.254.0.0", 16], ["172.16.0.0", 12], ["192.0.0.0", 24], ["192.168.0.0", 16], ["198.18.0.0", 15], ["224.0.0.0", 3]] as const) privadas.addSubnet(red, bits, "ipv4");
for (const [red, bits] of [["::", 127], ["fc00::", 7], ["fe80::", 10], ["ff00::", 8], ["64:ff9b::", 96], ["2001:db8::", 32]] as const) privadas.addSubnet(red, bits, "ipv6");

/** Una dirección a la que se puede enviar: pública, no de red interna ni del propio servidor. */
export function esPublica(ip: string): boolean {
  // Una IPv4 escrita dentro de una IPv6 se revisa como IPv4.
  const mapeada = /^::ffff:(\d+\.\d+\.\d+\.\d+)$/i.exec(ip)?.[1];
  const valor = mapeada ?? ip;
  const familia = net.isIP(valor);
  if (familia === 0) return false;
  if (familia === 6 && /^::ffff:/i.test(valor)) return false;
  return !privadas.check(valor, familia === 4 ? "ipv4" : "ipv6");
}

/** Revisa la dirección registrada: https, puerto normal, sin credenciales y con un nombre que resuelve a direcciones públicas. */
export async function destinoSeguro(raw: string): Promise<{ url: URL; ip: string; familia: 4 | 6 }> {
  let url: URL;
  try { url = new URL(raw); } catch { throw new Error("La dirección no es válida."); }
  if (url.protocol !== "https:" || url.username || url.password || (url.port && url.port !== "443")) throw new Error("La dirección debe empezar por https:// y usar el puerto normal.");
  const host = url.hostname.replace(/^\[|\]$/g, "");
  if (net.isIP(host)) throw new Error("La dirección debe usar un nombre de dominio, no un número.");
  const encontradas = await dns.lookup(host, { all: true }).catch(() => []);
  if (encontradas.length === 0 || !encontradas.every(item => esPublica(item.address))) throw new Error("La dirección no apunta a un servidor público.");
  return { url, ip: encontradas[0].address, familia: encontradas[0].family as 4 | 6 };
}

export const firmar = (secreto: string, cuerpo: string) => crypto.createHmac("sha256", secreto).update(cuerpo).digest("hex");

/** Entrega un cuerpo ya firmado. Se conecta a la dirección revisada, no vuelve a resolver el nombre y no sigue redirecciones. */
export async function entregar(raw: string, secreto: string, cuerpo: string): Promise<void> {
  const { url, ip, familia } = await destinoSeguro(raw);
  await new Promise<void>((resolve, reject) => {
    const request = https.request({
      host: url.hostname, servername: url.hostname, port: 443, path: `${url.pathname}${url.search}`, method: "POST", timeout: 8000,
      lookup: (_host, _options, done) => (done as (error: Error | null, address: string, family: number) => void)(null, ip, familia),
      headers: { "Content-Type": "application/json", "Content-Length": Buffer.byteLength(cuerpo), "User-Agent": "seguimiento-comparendos", "X-Firma": `sha256=${firmar(secreto, cuerpo)}` },
    }, response => {
      response.resume();
      const code = response.statusCode ?? 0;
      if (code >= 200 && code < 300) resolve(); else reject(new Error(`respondió ${code}`));
    });
    request.on("timeout", () => request.destroy(new Error("no respondió a tiempo")));
    request.on("error", error => reject(new Error((error as { code?: string }).code ?? error.message)));
    request.end(cuerpo);
  });
}

/**
 * Lo ocurrido en una empresa después de un momento, en orden. Se entrega por lotes, sin partir nunca un mismo
 * instante entre dos lotes, y con noventa segundos de margen para que una operación que aún no terminó de
 * guardarse no quede por detrás del punto de avance. `hasta` es ese punto, con la precisión completa de la base.
 */
export async function eventosDesde(empresaId: number, desde: Date | string): Promise<{ eventos: Evento[]; hasta: string | null }> {
  const { rows } = await db().query<{ tipo: Evento["tipo"]; ocurrido: Date; marca: string; datos: Evento["datos"] }>(
    `WITH e AS (
       SELECT 'comparendo.nuevo' AS tipo, k.primera_vez AS ocurrido, jsonb_build_object('numero', k.numero, 'placa', k.placa, 'autoridad', k.secretaria, 'infraccion', k.codigo_infraccion,
              'fecha', to_char(k.fecha_comparendo, 'YYYY-MM-DD'), 'valor_por_pagar', k.valor_pagar) AS datos FROM cartera k WHERE k.empresa_id = $1 AND k.primera_vez > $2
       UNION ALL
       SELECT 'comparendo.resuelto', k.dejo_de_figurar_at, jsonb_build_object('numero', k.numero, 'placa', k.placa, 'autoridad', k.secretaria, 'pagado', coalesce(k.pago_abierto = 'SI', false)) FROM cartera k
        WHERE k.empresa_id = $1 AND NOT k.figura AND k.dejo_de_figurar_at > $2
       UNION ALL
       SELECT 'peticion.enviada', p.envio_registrado_at, jsonb_build_object('codigo', p.codigo, 'autoridad', p.secretaria, 'comparendos', p.comparendos, 'valor', p.valor, 'medio', p.canal, 'radicado', p.radicado,
              'enviado', to_char(p.enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD')) FROM peticiones p
        WHERE p.empresa_id = $1 AND p.estado = 'enviado' AND p.envio_registrado_at > $2
       UNION ALL
       SELECT 'peticion.respondida', p.respuesta_registrada_at, jsonb_build_object('codigo', p.codigo, 'autoridad', p.secretaria, 'fecha', to_char(p.respuesta_at, 'YYYY-MM-DD'), 'sentido', p.respuesta_sentido) FROM peticiones p
        WHERE p.empresa_id = $1 AND p.respuesta_at IS NOT NULL AND p.respuesta_registrada_at > $2
     )
     SELECT tipo, ocurrido, to_char(ocurrido AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"') AS marca, datos FROM e
     WHERE ocurrido <= least(now() - interval '90 seconds', coalesce((SELECT ocurrido FROM e ORDER BY ocurrido OFFSET ${LOTE - 1} LIMIT 1), 'infinity'))
     ORDER BY ocurrido, tipo`,
    [empresaId, desde],
  );
  return { eventos: rows.map(row => ({ tipo: row.tipo, ocurrido: row.ocurrido.toISOString(), datos: row.datos })), hasta: rows.at(-1)?.marca ?? null };
}

/** Una vuelta: a cada destino activo se le entrega lo que tenga pendiente. Devuelve cuántos eventos salieron. */
export async function despachar(enviar: typeof entregar = entregar): Promise<number> {
  const { rows } = await db().query<{ id: number; empresa: number; url: string; secreto: string; desde: string }>(
    `SELECT id, empresa_id AS empresa, url, secreto, to_char(desde AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"') AS desde FROM avisos WHERE activo ORDER BY id`,
  );
  let total = 0;
  for (const destino of rows) {
    const { eventos, hasta } = await eventosDesde(destino.empresa, destino.desde);
    if (eventos.length === 0) continue;
    try {
      await enviar(destino.url, destino.secreto, JSON.stringify({ eventos }));
      await db().query("UPDATE avisos SET desde = $2::timestamptz, entregados = entregados + $3, fallos = 0, ultimo_ok_at = now(), ultimo_error = NULL WHERE id = $1", [destino.id, hasta, eventos.length]);
      total += eventos.length;
    } catch (error) {
      await db().query("UPDATE avisos SET fallos = fallos + 1, ultimo_error = $2, activo = fallos + 1 < $3 WHERE id = $1", [destino.id, String((error as Error).message).slice(0, 160), TOPE_FALLOS]);
    }
  }
  return total;
}

/** El servidor da una vuelta cada cinco minutos. */
export function programarAvisos() {
  let ocupado = false;
  const vuelta = async () => {
    if (ocupado) return;
    ocupado = true;
    try { await despachar(); } catch (error) { console.warn("[avisos] la vuelta falló:", (error as Error).name); } finally { ocupado = false; }
  };
  setInterval(vuelta, 5 * 60_000).unref();
}
