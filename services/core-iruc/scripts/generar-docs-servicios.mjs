// Genera la documentación de consumo por API de cada servicio del catálogo de IRUC.
// Lee iruc.catalog_services de la base de IRUC (psql) y escribe un Markdown por servicio en
// docs/integraciones/servicios/ más un índice README.md. La guía general sigue en docs/integraciones/guia-iruc-api.md.
//
// Uso (desde la raíz del repo):
//   node services/core-iruc/scripts/generar-docs-servicios.mjs [--db flit_iruc_e2e] [--psql "C:/Program Files/PostgreSQL/17/bin/psql.exe"]
//
// Requiere PGPASSWORD en el entorno (credencial local de desarrollo; no se escribe en el repo).

import { execFileSync } from "node:child_process";
import { mkdirSync, writeFileSync, readdirSync, unlinkSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const args = process.argv.slice(2);
const arg = (nombre, defecto) => {
  const i = args.indexOf(nombre);
  return i >= 0 && args[i + 1] ? args[i + 1] : defecto;
};
const db = arg("--db", "flit_iruc_e2e");
const psql = arg("--psql", "C:/Program Files/PostgreSQL/17/bin/psql.exe");

const raiz = resolve(dirname(fileURLToPath(import.meta.url)), "../../..");
const salida = join(raiz, "docs", "integraciones", "servicios");

const sql = `
select coalesce(json_agg(t order by t.code), '[]'::json)::text from (
  select code, name, category, method, parameters, response_map
  from iruc.catalog_services
  where status = 'Activo'
) t;`;

const crudo = execFileSync(
  psql,
  ["-h", "127.0.0.1", "-p", "5432", "-U", "postgres", "-d", db, "-tAX", "-c", sql],
  { encoding: "utf8", env: process.env },
).trim();
const servicios = JSON.parse(crudo);

const BASE = "{URL_API}";
const RUTA_PASE = `${BASE}/api/v1/external/auth/token`;
const ruta = (codigo) => `${BASE}/api/v1/external/iruc/consultas/${codigo}`;

// Parámetros que el cliente de API envía: solo los de origen "usuario". Los "fijo" los pone FLIT y no se envían.
const parametrosUsuario = (s) => (s.parameters ?? []).filter((p) => p.origen === "usuario");
const parametrosFijos = (s) => (s.parameters ?? []).filter((p) => p.origen === "fijo");
const camposRespuesta = (s) => (s.response_map ?? []).filter((m) => m.campoIruc);

function documentar(s) {
  const usuario = parametrosUsuario(s);
  const etiquetaDato = usuario.map((p) => p.etiqueta || p.nombre).join(" + ") || "Dato a consultar";
  const fijos = parametrosFijos(s);
  const campos = camposRespuesta(s);
  const ejemploDato = "VALOR_A_CONSULTAR";
  const lineas = [];

  lineas.push(`# ${s.name}`, "");
  lineas.push(`> Código: \`${s.code}\` · Categoría: ${s.category} · Generado desde el catálogo de IRUC. No editar a mano:`);
  lineas.push("> regenera con \`services/core-iruc/scripts/generar-docs-servicios.mjs\`.", "");
  lineas.push("Guía general de autenticación y errores: [guia-iruc-api.md](../guia-iruc-api.md).", "");

  lineas.push("## Qué envías", "");
  lineas.push(`- **Ruta:** \`POST ${ruta(s.code)}\``);
  lineas.push("- **Autorización:** `Authorization: Bearer {accessToken}` (el token se obtiene en `/api/v1/external/auth/token`).");
  lineas.push("- **Cuerpo:**", "", "```json", `{"dato": "${ejemploDato}"}`, "```", "");
  lineas.push(`- **Qué va en \`dato\`:** ${etiquetaDato}.`);
  if (fijos.length > 0) {
    lineas.push(
      "- **Lo completa FLIT (no lo envías):** " +
        fijos.map((p) => `\`${p.nombre}\` = \`${p.valorFijo}\``).join(", ") +
        ".",
    );
  }
  lineas.push("");

  lineas.push("## Qué recibes", "");
  lineas.push("La respuesta 200 es `{\"mensaje\": \"...\", \"cupoRestante\": N, \"datos\": \"...\"}`. En `datos` viene **texto JSON**: conviértelo con `JSON.parse`.", "");
  if (campos.length > 0) {
    lineas.push("| Campo en `datos` | Significado para IRUC | Origen en el proveedor |", "| --- | --- | --- |");
    for (const c of campos) {
      lineas.push(`| \`${c.campoIruc}\` | ${c.campoIruc} | \`${c.campoProveedor}\` |`);
    }
  } else {
    lineas.push("Este servicio no define campos: `datos` trae la respuesta completa del proveedor.");
  }
  lineas.push("");

  lineas.push("## Ejemplo con curl", "");
  lineas.push("```bash");
  lineas.push("# 1. Obtener el token de acceso");
  lineas.push(`curl -X POST "${RUTA_PASE}" \\`);
  lineas.push(`  -H "Content-Type: application/json" \\`);
  lineas.push(`  -d '{"clientId": "TU_IDENTIFICADOR", "clientSecret": "TU_SECRETO"}'`);
  lineas.push("");
  lineas.push("# 2. Consultar con el accessToken del paso 1");
  lineas.push(`curl -X POST "${ruta(s.code)}" \\`);
  lineas.push(`  -H "Authorization: Bearer $ACCESS_TOKEN" \\`);
  lineas.push(`  -H "Content-Type: application/json" \\`);
  lineas.push(`  -d '{"dato": "${ejemploDato}"}'`);
  lineas.push("```", "");

  lineas.push("## Ejemplo con JavaScript", "");
  lineas.push("```js");
  lineas.push(`const respuestaToken = await fetch("${RUTA_PASE}", {`);
  lineas.push(`  method: "POST",`);
  lineas.push(`  headers: { "Content-Type": "application/json" },`);
  lineas.push(`  body: JSON.stringify({ clientId: "TU_IDENTIFICADOR", clientSecret: "TU_SECRETO" }),`);
  lineas.push("}).then((r) => r.json());");
  lineas.push("");
  lineas.push(`const r = await fetch("${ruta(s.code)}", {`);
  lineas.push(`  method: "POST",`);
  lineas.push(`  headers: { Authorization: \`Bearer \${respuestaToken.accessToken}\`, "Content-Type": "application/json" },`);
  lineas.push(`  body: JSON.stringify({ dato: "${ejemploDato}" }),`);
  lineas.push("});");
  lineas.push("const { mensaje, cupoRestante, datos } = await r.json();");
  lineas.push("const detalle = JSON.parse(datos);");
  lineas.push("```", "");

  lineas.push("## Errores", "");
  lineas.push("| Código | Significado |", "| --- | --- |");
  lineas.push("| 400 | Falta `dato` o el cuerpo no es JSON válido. |");
  lineas.push("| 401 | El token de acceso venció o no es válido. |");
  lineas.push("| 403 | El token de acceso no está asociado a una compañía. |");
  lineas.push("| 404 | El servicio no está habilitado para la compañía. |");
  lineas.push("| 409 `sin_credencial` | El proveedor del servicio no tiene credencial configurada. |");
  lineas.push("| 409 `cupo_agotado` | La compañía no tiene cupo para este servicio. |");
  lineas.push("| 502 | El proveedor falló. No se descuenta cupo. |", "");

  return { nombre: s.name, codigo: s.code, texto: lineas.join("\n") };
}

mkdirSync(salida, { recursive: true });
for (const f of readdirSync(salida)) {
  if (f.endsWith(".md") && f !== "README.md") unlinkSync(join(salida, f));
}

const docs = servicios.map(documentar);
for (const d of docs) {
  writeFileSync(join(salida, `${d.codigo}.md`), d.texto, "utf8");
}

const indice = [
  "# Servicios de IRUC por API",
  "",
  "Una página por servicio del catálogo. Cada una indica la ruta, qué va en `dato`, qué campos devuelve y ejemplos en curl y JavaScript.",
  "La guía general (token de acceso, consulta y errores) está en [../guia-iruc-api.md](../guia-iruc-api.md).",
  "",
  "| Servicio | Código | Documentación |",
  "| --- | --- | --- |",
  ...docs.map((d) => `| ${d.nombre} | \`${d.codigo}\` | [${d.codigo}.md](${d.codigo}.md) |`),
  "",
].join("\n");
writeFileSync(join(salida, "README.md"), indice, "utf8");

console.log(`Generados ${docs.length} documentos en ${salida}`);
