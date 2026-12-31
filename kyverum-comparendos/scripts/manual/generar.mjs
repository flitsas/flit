/**
 * Manual del sistema en PDF con el Diseño Inteligente (paleta FLIT): portada, índice, un capítulo por módulo con su
 * ilustración y las capturas de las pruebas en vivo (scripts/manual/capturas.mjs) puestas en el paso que muestran.
 * Fuente: docs/manual/usuario.md y docs/manual/administracion.md. Salida: server/assets/manual-del-sistema.pdf, que la
 * plataforma entrega en /api/manual.pdf solo con sesión iniciada.
 *
 * Uso: CHROMIUM=/ruta/chrome MANUAL_VERSION=<commit> node scripts/manual/generar.mjs
 */
import fs from "node:fs";
import path from "node:path";
import { marked } from "marked";
import { chromium } from "playwright-core";

const RAIZ = path.resolve(import.meta.dirname, "../..");
const DOCS = path.join(RAIZ, "docs/manual");
const CAPTURAS = path.join(DOCS, "capturas");
const ILUS = path.join(RAIZ, "client/public/ilustraciones");
const SALIDA = path.join(RAIZ, "server/assets/manual-del-sistema.pdf");
const FECHA = new Intl.DateTimeFormat("es-CO", { day: "numeric", month: "long", year: "numeric", timeZone: "America/Bogota" }).format(new Date());
const VERSION = process.env.MANUAL_VERSION ?? "";

const datos = (archivo, tipo) => `data:${tipo};base64,${fs.readFileSync(archivo).toString("base64")}`;
const fuente = peso => datos(path.join(RAIZ, `server/assets/poppins-${peso}.woff`), "font/woff");
const ilustracion = nombre => datos(path.join(ILUS, `${nombre}.webp`), "image/webp");

/** Dónde va cada captura: el primer título que coincide, en el orden del manual. Cada una se usa una vez. */
const FIGURAS = [
  [/^Ingresar$/, "ingreso", "Pantalla de ingreso."],
  [/^La barra superior$/, "menu-usuario", "Menú de la cuenta, abierto por un usuario de consulta."],
  [/^2\. Tablero$/, "tablero", "Tablero de la empresa."],
  [/^Las tareas de «Para hoy»$/, "tablero-para-hoy", "«Para hoy»: cada tarea lleva a resolverla."],
  [/^3\. Comparendos/, "comparendos", "Seguimiento de comparendos."],
  [/^Paso a paso: ver el detalle de un comparendo$/, "comparendo-detalle", "Detalle de un comparendo en seguimiento."],
  [/^4\. Flota/, "flota", "Flota: comparendos pendientes por vehículo."],
  [/^Paso a paso: agregar vehículos/, "flota-agregar", "Agregar vehículos a la flota."],
  [/^La ficha del comparendo$/, "ficha-comparendo", "Ficha del comparendo con «Qué conviene hacer»."],
  [/^Paso a paso: solicitar el pago/, "solicitar-pago", "Solicitar el pago de un comparendo."],
  [/^5\. Conductores$/, "conductores", "Conductores de la empresa."],
  [/^Paso a paso: cargar conductores/, "conductores-cargar", "Cargar conductores desde un archivo."],
  [/^6\. Impuesto vehicular$/, "impuestos", "Impuesto vehicular por vehículo."],
  [/^Paso a paso: cargar un estado de cuenta/, "impuestos-cargar", "Cargar un estado de cuenta del impuesto."],
  [/^7\. Pagos$/, "pagos", "Pagos de comparendos."],
  [/^Paso a paso: registrar pagos/, "pagos-registrar", "Registrar pagos."],
  [/^8\. Puntos de fotodetección$/, "puntos", "Puntos de fotodetección por autoridad."],
  [/^9\. Estadísticas$/, "estadisticas", "Estadísticas de la flota."],
  [/^10\. Derechos de petición$/, "peticiones", "Derechos de petición por etapa."],
  [/^Paso a paso: completar los datos de quien firma/, "peticiones-firma", "Quién firma y dónde responde la autoridad."],
  [/^11\. Cambio de infractor$/, "cambio-de-infractor", "Cambio de infractor."],
  [/^12\. Recobro$/, "recobro", "Recobro de comparendos al locatario."],
  [/^Paso a paso: cargar contratos/, "recobro-cargar", "Cargar contratos."],
  [/^Paso a paso: compartir con el cliente un enlace/, "recobro-enlace", "Enlace de solo lectura creado para el cliente."],
  [/^Lo que ve el cliente con el enlace/, "portal-locatario", "Lo que ve el cliente: su contrato y la carpeta PESV del vehículo."],
  [/^13\. Aprobaciones$/, "aprobaciones", "Aprobaciones."],
  [/^14\. Secretarías de tránsito$/, "secretarias", "Secretarías de tránsito."],
  [/^15\. Plantilla de documentos$/, "plantilla", "Plantilla de documentos."],
  [/^16\. Fundamento legal$/, "fundamento", "Fundamento legal."],
  [/^18\. Control del activo/, "activos", "Control del activo: riesgo por vehículo."],
  [/^Las cifras de arriba$/, "activos-indicadores", "Indicadores del mes para la gerencia."],
  [/^Las vistas$/, "activos-cumplimiento", "Vista de cumplimiento por contrato."],
  [/^Paso a paso: conciliar vehículos/, "activos-conciliacion", "Conciliación del inventario."],
  [/^Paso a paso: registrar un siniestro o un mantenimiento/, "activos-registrar-siniestro", "Registrar un siniestro."],
  [/^Paso a paso: cargar por archivo \(administrador\)$/, "activos-siniestros", "Vista de siniestros, con sus cargas."],
  [/^La ficha del vehículo$/, "ficha-vehiculo", "Ficha del vehículo."],
  [/^19\. PESV/, "pesv", "PESV: nivel, pasos e indicadores del año."],
  [/^Las partes del PESV$/, "pesv-plan", "Plan anual del PESV."],
  [/^Paso a paso: registrar los datos del PESV/, "pesv-datos", "Datos del PESV."],
  [/^Paso a paso: registrar la medición de un indicador$/, "pesv-indicadores", "Indicadores mínimos del PESV."],
  [/^2\. Usuarios$/, "usuarios", "Usuarios de la empresa."],
  [/^4\. Contraseña temporal y cambio de clave$/, "cambiar-clave", "Cambiar la contraseña."],
  [/^5\. Integraciones$/, "integraciones", "Integraciones con los sistemas de la empresa."],
  [/^6\. Empresas$/, "empresas", "Empresas de la plataforma (superusuario)."],
];

/** Ilustración de cada capítulo, por el comienzo de su título. */
const ILUSTRACION = [
  [/^1\. Antes de empezar/, "ingreso-seguimiento"], [/^2\. Tablero/, "tablero"], [/^3\. Comparendos/, "comparendos"],
  [/^4\. Flota/, "flota"], [/^5\. Conductores/, "conductores"], [/^6\. Impuesto/, "impuestos"], [/^7\. Pagos/, "pagos"],
  [/^8\. Puntos/, "puntos"], [/^9\. Estadísticas/, "estadisticas"], [/^10\. Derechos/, "peticiones"],
  [/^11\. Cambio de infractor/, "contraventor"], [/^12\. Recobro/, "recobro"], [/^13\. Aprobaciones/, "aprobaciones"],
  [/^14\. Secretarías/, "secretarias"], [/^15\. Plantilla/, "plantilla"], [/^16\. Fundamento/, "fundamento"],
  [/^17\. Mensajes/, "vacio"], [/^18\. Control del activo/, "activos"], [/^19\. PESV/, "pesv"],
  [/^1\. Cuentas y roles/, "usuarios"], [/^2\. Usuarios/, "usuarios"], [/^3\. Resumen diario/, "tablero"],
  [/^4\. Contraseña/, "clave"], [/^5\. Integraciones/, "integraciones"], [/^6\. Empresas/, "empresas"],
  [/^7\. Datos personales/, "conductores"], [/^8\. Registro de auditoría/, "fundamento"],
];

const escapar = t => t.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
const usadas = new Set();
let numeroFigura = 0;
const faltantes = [];

/** Markdown de un manual a capítulos HTML. */
function capitulos(archivo, parte) {
  let md = fs.readFileSync(path.join(DOCS, archivo), "utf8");
  md = md.replace(/^# .*\n/, "");
  md = md.replace(/^## Contenido\n[\s\S]*?(?=^## )/m, "");
  md = md.replace(/\[([^\]]+)\]\((?!https?:)[^)]*\)/g, "$1"); // enlaces internos: solo el texto
  md = md.replace(/^---\s*$/gm, "");
  const [intro, ...trozos] = md.split(/^## /m);
  const salida = [];
  for (const trozo of trozos) {
    const titulo = trozo.split("\n")[0].trim();
    let cuerpo = trozo.slice(trozo.indexOf("\n") + 1);
    // Figuras bajo el título del capítulo y bajo los subtítulos que muestran.
    const figuraDe = texto => {
      const f = FIGURAS.find(([patron, nombre]) => !usadas.has(nombre) && patron.test(texto));
      if (!f) return "";
      const [, nombre, pie] = f;
      const ruta = path.join(CAPTURAS, `${nombre}.jpg`);
      if (!fs.existsSync(ruta)) { faltantes.push(nombre); return ""; }
      usadas.add(nombre); numeroFigura += 1;
      return `\n<figure class="figura"><img src="${datos(ruta, "image/jpeg")}" alt="${escapar(pie)}"><figcaption><b>Figura ${numeroFigura}.</b> ${escapar(pie)}</figcaption></figure>\n\n`;
    };
    const inicial = figuraDe(titulo);
    cuerpo = cuerpo.replace(/^(#{3,4}) (.+)$/gm, (linea, _n, sub) => `${linea}\n${figuraDe(sub.trim())}`);
    const ilus = ILUSTRACION.find(([patron]) => patron.test(titulo))?.[1];
    const id = `${parte}-${titulo.split(".")[0]}`;
    salida.push({ id, titulo, html: `<section class="capitulo" id="${id}">
      <header class="capitulo__cabeza">
        ${ilus ? `<img class="capitulo__ilus" src="${ilustracion(ilus)}" alt="">` : ""}
        <div><p class="eyebrow">${parte === "u" ? "Manual de usuario" : "Administración"}</p><h2>${escapar(titulo)}</h2></div>
      </header>
      ${inicial}${marked.parse(cuerpo)}
    </section>` });
  }
  return { intro: marked.parse(intro), capitulos: salida };
}

const usuario = capitulos("usuario.md", "u");
const admin = capitulos("administracion.md", "a");
const indice = lista => lista.map(c => `<li><a href="#${c.id}">${escapar(c.titulo)}</a></li>`).join("");

const css = `
@font-face { font-family: "Poppins"; font-weight: 400; src: url("${fuente(400)}") format("woff"); }
@font-face { font-family: "Poppins"; font-weight: 600; src: url("${fuente(600)}") format("woff"); }
:root { --tinta: #162744; --texto: #14233d; --texto-2: #48556b; --texto-3: #60708a; --borde: #e2e8f3; --hundido: #edf2fa;
  --cielo: #e1eafa; --turquesa: #00dbd5; --turquesa-texto: #008481; --linea: #4c85e6; --aviso: #a04305; --aviso-suave: #fdf0e6; }
@page { size: A4; margin: 18mm 16mm 18mm 16mm; }
* { box-sizing: border-box; }
html { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
body { font-family: "Poppins", sans-serif; color: var(--texto); font-size: 9.6pt; line-height: 1.55; margin: 0; }
h2, h3, h4 { color: var(--tinta); font-weight: 600; line-height: 1.25; }
h2 { font-size: 20pt; margin: 0; letter-spacing: -0.01em; }
h3 { font-size: 12.5pt; margin: 18pt 0 6pt; break-after: avoid; }
h4 { font-size: 10.5pt; margin: 12pt 0 4pt; break-after: avoid; }
p { margin: 0 0 7pt; }
strong { font-weight: 600; color: var(--tinta); }
code { font-family: ui-monospace, Menlo, monospace; font-size: 8.6pt; background: var(--hundido); padding: 0.5pt 3pt; border-radius: 3pt; }
ul, ol { margin: 0 0 8pt; padding-left: 16pt; }
li { margin: 0 0 3pt; }
a { color: inherit; text-decoration: none; }
.eyebrow { text-transform: uppercase; letter-spacing: 0.14em; font-size: 7.5pt; font-weight: 600; color: var(--turquesa-texto); margin: 0 0 3pt; }
table { width: 100%; border-collapse: separate; border-spacing: 0; margin: 4pt 0 10pt; font-size: 8.6pt; border: 1px solid var(--borde); border-radius: 8pt; overflow: hidden; break-inside: auto; }
thead th { background: var(--hundido); color: var(--texto-2); text-align: left; font-weight: 600; text-transform: uppercase; letter-spacing: 0.06em; font-size: 7pt; padding: 6pt 8pt; }
td { padding: 5pt 8pt; border-top: 1px solid var(--borde); vertical-align: top; }
tr { break-inside: avoid; }
.portada { height: 257mm; display: flex; flex-direction: column; justify-content: space-between; break-after: page; position: relative; overflow: hidden;
  background: linear-gradient(160deg, #ffffff 0%, #f3f7fd 55%, var(--cielo) 100%); border-radius: 14pt; padding: 26mm 20mm; }
.portada::before { content: ""; position: absolute; width: 120mm; height: 120mm; border-radius: 50%; background: var(--turquesa); right: -40mm; top: -50mm; }
.portada::after { content: ""; position: absolute; width: 150mm; height: 150mm; border-radius: 50%; border: 1px solid var(--linea); opacity: 0.35; left: -60mm; bottom: -70mm; }
.portada__logo { height: 34pt; position: relative; }
.portada h1 { font-size: 34pt; line-height: 1.08; color: var(--tinta); margin: 0 0 10pt; letter-spacing: -0.02em; position: relative; }
.portada__sub { font-size: 12pt; color: var(--texto-2); max-width: 120mm; position: relative; }
.portada__ilus { width: 72mm; align-self: flex-end; position: relative; }
.portada__sello { display: inline-block; background: var(--tinta); color: #fff; border-radius: 999px; padding: 5pt 12pt; font-size: 8.5pt; font-weight: 600; position: relative; }
.portada__pie { font-size: 8pt; color: var(--texto-3); position: relative; }
.indice { break-after: page; }
.indice h2 { margin-bottom: 10pt; }
.indice ol { columns: 2; column-gap: 12mm; padding-left: 14pt; }
.indice li { break-inside: avoid; margin-bottom: 4pt; }
.intro { background: var(--hundido); border-radius: 10pt; padding: 10pt 12pt; margin-bottom: 12pt; color: var(--texto-2); }
.capitulo { break-before: page; }
.capitulo__cabeza { display: flex; align-items: center; gap: 12pt; padding: 12pt 14pt; margin-bottom: 12pt; border-radius: 12pt; border: 1px solid var(--borde);
  background: linear-gradient(120deg, #ffffff 0%, #f3f7fd 70%, var(--cielo) 100%); position: relative; overflow: hidden; }
.capitulo__cabeza::after { content: ""; position: absolute; width: 34mm; height: 34mm; border-radius: 50%; background: var(--turquesa); right: -12mm; top: -18mm; }
.capitulo__ilus { width: 48pt; height: 48pt; object-fit: contain; }
.capitulo__cabeza h2 { position: relative; }
.figura { margin: 6pt 0 12pt; break-inside: avoid; }
.figura img { width: 100%; border: 1px solid var(--borde); border-radius: 8pt; box-shadow: 0 2pt 8pt rgba(22, 39, 68, 0.08); display: block; max-height: 150mm; object-fit: contain; object-position: left top; background: #fff; }
.figura figcaption { font-size: 7.8pt; color: var(--texto-3); margin-top: 4pt; }
.figura figcaption b { color: var(--tinta); }
.parte { break-before: page; height: 240mm; display: flex; flex-direction: column; justify-content: center; }
.parte h2 { font-size: 28pt; }
`;

const logo = datos(path.join(RAIZ, "client/public/flit-logo.svg"), "image/svg+xml");
const html = `<!doctype html><html lang="es"><head><meta charset="utf-8"><title>Manual del sistema · Seguimiento de comparendos</title><style>${css}</style></head><body>
<section class="portada">
  <img class="portada__logo" src="${logo}" alt="FLIT">
  <div>
    <p class="eyebrow">Seguimiento de comparendos</p>
    <h1>Manual del sistema</h1>
    <p class="portada__sub">Cada pantalla y cada paso, con capturas de pruebas reales hechas en vivo con los roles de usuario, administrador y superusuario.</p>
    <p><span class="portada__sello">Probado en vivo el ${FECHA}${VERSION ? ` · versión ${escapar(VERSION)}` : ""}</span></p>
  </div>
  <img class="portada__ilus" src="${ilustracion("tablero")}" alt="">
  <p class="portada__pie">Las capturas usan cuentas y datos de prueba. Documento para uso de las empresas que operan la plataforma.</p>
</section>
<section class="indice">
  <p class="eyebrow">Contenido</p><h2>Índice</h2>
  <h3>Manual de usuario</h3><ol>${indice(usuario.capitulos)}</ol>
  <h3>Administración</h3><ol>${indice(admin.capitulos)}</ol>
</section>
<div class="intro">${usuario.intro}</div>
${usuario.capitulos.map(c => c.html).join("\n")}
<section class="parte"><p class="eyebrow">Segunda parte</p><h2>Administración</h2><div class="intro">${admin.intro}</div></section>
${admin.capitulos.map(c => c.html).join("\n")}
</body></html>`;

const sinUsar = FIGURAS.map(f => f[1]).filter(n => !usadas.has(n) && !faltantes.includes(n));
const browser = await chromium.launch({ headless: true, executablePath: process.env.CHROMIUM || undefined });
const page = await browser.newPage();
await page.setContent(html, { waitUntil: "load" });
await page.evaluate(() => document.fonts.ready);
const pie = `<div style="font-family: sans-serif; font-size: 7pt; color: #60708a; width: 100%; padding: 0 16mm; display: flex; justify-content: space-between;"><span>Manual del sistema · Seguimiento de comparendos</span><span><span class="pageNumber"></span> de <span class="totalPages"></span></span></div>`;
await page.pdf({ path: SALIDA, format: "A4", printBackground: true, displayHeaderFooter: true, headerTemplate: "<span></span>", footerTemplate: pie,
  margin: { top: "16mm", bottom: "18mm", left: "16mm", right: "16mm" }, outline: true, tagged: true });
await browser.close();
console.log(`PDF: ${path.relative(RAIZ, SALIDA)} · ${numeroFigura} figuras · ${(fs.statSync(SALIDA).size / 1048576).toFixed(1)} MB`);
if (faltantes.length) console.log(`Capturas que faltan: ${faltantes.join(", ")}`);
if (sinUsar.length) { console.log(`Figuras sin título donde ponerlas: ${sinUsar.join(", ")}`); process.exitCode = 1; }
