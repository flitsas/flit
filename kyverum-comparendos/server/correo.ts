/**
 * Correo de la plataforma: el resumen diario de lo que cada empresa tiene por hacer. La cuenta de envío se toma del
 * entorno del servidor; sin ella, la plataforma funciona igual y simplemente no envía.
 */
import dns from "node:dns/promises";
import net from "node:net";
import nodemailer from "nodemailer";
import type { Tarea } from "./tareas";

const SITIO = process.env.SITIO_URL ?? "https://comparendos.kyverum.com";
export const correoConfigurado = () => Boolean(process.env.SMTP_HOST && process.env.SMTP_USER && process.env.SMTP_PASS);

let transporte: nodemailer.Transporter | null = null;
/**
 * El servicio de correo responde por varias direcciones y desde este servidor no todas contestan siempre: unas veces
 * falla IPv6 y otras alguna de IPv4. Se prueban una por una hasta dar con una que salude y autentique; el
 * certificado se valida siempre con el nombre real.
 */
/** Milisegundos que tarda una dirección en saludar, o null si no contesta en cuatro segundos. */
function saludo(ip: string, port: number): Promise<number | null> {
  return new Promise(resolve => {
    const inicio = Date.now();
    const socket = net.connect({ host: ip, port, timeout: 4000 });
    const fin = (value: number | null) => { socket.destroy(); resolve(value); };
    socket.once("data", () => fin(Date.now() - inicio));
    socket.once("timeout", () => fin(null));
    socket.once("error", () => fin(null));
  });
}
/** Direcciones del servicio de correo, primero las que saludan más rápido desde este servidor. */
async function direcciones(): Promise<{ host: string; puerto: number; ips: string[] }> {
  if (!correoConfigurado()) throw new Error("El correo de la plataforma no está configurado.");
  const host = process.env.SMTP_HOST!, puerto = Number(process.env.SMTP_PORT ?? 587);
  const [v4, v6] = await Promise.all([dns.resolve4(host).catch(() => [] as string[]), dns.resolve6(host).catch(() => [] as string[])]);
  // Se alternan las dos familias para no gastar todos los intentos en la que esté fallando.
  const candidatas: string[] = [];
  for (let index = 0; index < Math.max(v4.length, v6.length); index += 1) { if (v4[index]) candidatas.push(v4[index]); if (v6[index]) candidatas.push(v6[index]); }
  const medidas = await Promise.all(candidatas.slice(0, 16).map(async ip => ({ ip, ms: await saludo(ip, puerto) })));
  return { host, puerto, ips: [...medidas.filter(item => item.ms !== null).sort((x, y) => x.ms! - y.ms!), ...medidas.filter(item => item.ms === null)].map(item => item.ip).slice(0, 8) };
}
const transporteA = (host: string, puerto: number, ip: string) => nodemailer.createTransport({
  // Conexión que se conserva: los correos siguientes salen por la que ya funcionó.
  pool: true, maxConnections: 1, maxMessages: 100,
  host: ip, port: puerto, secure: false, requireTLS: true, tls: { servername: host },
  auth: { user: process.env.SMTP_USER, pass: process.env.SMTP_PASS },
  // Cuando la conexión se logra, tarda menos de un segundo; cuando no, se queda muda. Por eso los plazos son cortos.
  connectionTimeout: 4000, greetingTimeout: 4000, socketTimeout: 9000,
});

const esc = (text: string) => text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
const numero = (value: number) => Math.round(value).toLocaleString("es-CO");
const fechaLarga = () => new Intl.DateTimeFormat("es-CO", { dateStyle: "full", timeZone: "America/Bogota" }).format(new Date());

/** Asunto, texto y HTML del resumen de una empresa. Sin fondos de color: texto, cifras y enlaces. */
export function resumen(empresa: { id: number; nombre: string }, tareas: Tarea[]): { subject: string; text: string; html: string } {
  const urgentes = tareas.filter(item => item.tono === "urgente").length;
  const enlace = (href: string) => `${SITIO}${href}`;
  const subject = `${empresa.nombre}: ${tareas.length === 1 ? "1 frente por atender" : `${tareas.length} frentes por atender`}${urgentes ? ` (${urgentes === 1 ? "1 urgente" : `${urgentes} urgentes`})` : ""}`;
  const linea = (item: Tarea) => `${numero(item.cifra)} ${item.titulo}. ${item.detalle}${item.valor ? ` ${item.valorRotulo ? `${item.valorRotulo} ` : ""}$ ${numero(item.valor)}.` : ""}`;
  const text = [
    `Seguimiento de comparendos. ${empresa.nombre}, ${fechaLarga()}.`, "",
    ...tareas.map(item => `${item.tono === "urgente" ? "URGENTE. " : ""}${linea(item)}\n${enlace(item.href)}`), "",
    `Tablero: ${enlace("/")}`, "", "Recibes este resumen porque tu cuenta lo tiene activado. Puedes desactivarlo en Usuarios.",
  ].join("\n");
  const filas = tareas.map(item => `
    <tr>
      <td style="padding:14px 16px 14px 0;border-bottom:1px solid #e3e8f0;vertical-align:top;font-size:24px;font-weight:600;color:${item.tono === "urgente" ? "#c23c00" : "#3d5fd9"};text-align:right;white-space:nowrap">${numero(item.cifra)}</td>
      <td style="padding:14px 0;border-bottom:1px solid #e3e8f0;vertical-align:top;font-size:14px;line-height:1.5;color:#162744">
        <strong>${esc(item.titulo)}</strong><br>
        <span style="color:#4a5878">${esc(item.detalle)}${item.valor ? ` ${item.valorRotulo ? `${esc(item.valorRotulo)} ` : ""}$ ${numero(item.valor)}.` : ""}</span><br>
        <a href="${esc(enlace(item.href))}" style="color:#3d5fd9;font-weight:600;text-decoration:none">${esc(item.accion)}</a>
      </td>
    </tr>`).join("");
  const html = `<!doctype html><html lang="es"><body style="margin:0;padding:0;background:#ffffff;font-family:Arial,Helvetica,sans-serif;color:#162744">
  <table role="presentation" width="100%" cellspacing="0" cellpadding="0"><tr><td align="center" style="padding:28px 16px">
    <table role="presentation" width="600" cellspacing="0" cellpadding="0" style="max-width:600px;width:100%">
      <tr><td style="font-size:12px;letter-spacing:1px;text-transform:uppercase;color:#3d5fd9;font-weight:600">Seguimiento de comparendos</td></tr>
      <tr><td style="padding-top:6px;font-size:22px;font-weight:600;line-height:1.3">${esc(empresa.nombre)}</td></tr>
      <tr><td style="padding-top:4px;font-size:14px;color:#4a5878">${esc(fechaLarga())}. ${tareas.length === 1 ? "Hay un frente por atender." : `Hay ${tareas.length} frentes por atender.`}</td></tr>
      <tr><td style="padding-top:14px"><table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="border-top:1px solid #e3e8f0">${filas}</table></td></tr>
      <tr><td style="padding-top:22px"><a href="${esc(enlace("/"))}" style="display:inline-block;padding:12px 22px;border:1.5px solid #162744;border-radius:999px;color:#162744;font-size:14px;font-weight:600;text-decoration:none">Abrir el tablero</a></td></tr>
      <tr><td style="padding-top:26px;font-size:12px;line-height:1.5;color:#5d6b86">Recibes este resumen porque tu cuenta lo tiene activado. Puedes desactivarlo en Usuarios.</td></tr>
    </table>
  </td></tr></table></body></html>`;
  return { subject, text, html };
}

/** Cierra la conexión de correo que quedó abierta; lo usan los procesos que terminan al acabar de enviar. */
export function cerrarCorreo() { transporte?.close(); transporte = null; }

/**
 * Envía un correo. El intento de envío es la prueba de la conexión: se va dirección por dirección hasta que una lo
 * entregue, y esa se conserva para los siguientes. Un rechazo de autenticación a veces es pasajero y de una sola
 * dirección, así que se dan tres oportunidades antes de dar la cuenta por rechazada.
 */
const INTENTOS = 24;
export async function enviar(to: string, mensaje: { subject: string; text: string; html: string }): Promise<void> {
  const carta = { from: `"FLIT Seguimiento de comparendos" <${process.env.SMTP_USER}>`, to, ...mensaje };
  if (transporte) {
    try { await transporte.sendMail(carta); return; } catch { cerrarCorreo(); }
  }
  const { host, puerto, ips } = await direcciones();
  let ultimo: unknown = new Error("El servicio de correo no devolvió direcciones.");
  let rechazos = 0;
  // Desde esta red la conexión segura con el servicio solo se completa una de cada cuatro veces, sin importar la
  // dirección. Se hacen muchos intentos cortos, rotando direcciones, en vez de pocos largos.
  for (let intento = 0; intento < INTENTOS && ips.length > 0; intento += 1) {
    const ip = ips[intento % ips.length];
    const candidato = transporteA(host, puerto, ip);
    try { await candidato.sendMail(carta); transporte = candidato; return; } catch (error) {
      candidato.close();
      ultimo = error;
      if ((error as { code?: string }).code === "EAUTH" && (rechazos += 1) >= 3) break;
    }
  }
  throw ultimo;
}
