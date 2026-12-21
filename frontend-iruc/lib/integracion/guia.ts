/**
 * Guía de consulta por API de IRUC. Es la misma información que `docs/integraciones/guia-iruc-api.md`, armada con la URL
 * del ambiente y el código del servicio. Sin dependencias de React: así la pantalla y las pruebas la usan igual.
 */

/** Marcador visible cuando el ambiente no tiene la URL de la API configurada. */
export const MARCADOR_URL_API = "{URL_API_FLIT}";
/** Marcador del código del servicio cuando la guía no se abre desde un servicio concreto. */
export const MARCADOR_SERVICIO = "{codigo_del_servicio}";

/** URL base de la API externa de FLIT para este ambiente (sin `/` final). Vacía si no está configurada. */
export function urlApiConfigurada(): string {
  return (process.env.NEXT_PUBLIC_IRUC_API_EXTERNA_URL ?? "").replace(/\/+$/, "");
}

/** URL pública del inicio de sesión (identidad) para pedir el token desde Postman. Vacía si no está configurada. */
export function urlIdentidadConfigurada(): string {
  return (process.env.NEXT_PUBLIC_IRUC_IDENTIDAD_URL ?? "").replace(/\/+$/, "");
}

export interface FilaGuia {
  codigo: string;
  significado: string;
}

export interface GuiaIntegracion {
  baseUrl: string;
  urlConfigurada: boolean;
  servicio: string;
  pasos: string[];
  rutaPase: string;
  rutaConsulta: string;
  cuerpoPase: string;
  respuestaPase: string;
  cuerpoConsulta: string;
  respuestaExito: string;
  respuestas: FilaGuia[];
  curl: string;
  javascript: string;
}

/** Estados de habilitación en los que la compañía puede consultar por API. */
export const ESTADOS_CONSULTABLES = ["Activa", "PorAgotarse"] as const;

export interface GuiaServicio {
  baseUrl: string;
  urlConfigurada: boolean;
  codigo: string;
  /** Qué escribe quien consulta (p. ej. «Cédula del conductor»). */
  campoConsulta: string;
  /** Nombre con el que el servicio recibe el dato: es la clave del JSON que se envía (p. ej. «cedula»). */
  claveConsulta: string;
  /** Nombres con los que IRUC muestra cada campo que devuelve el servicio. Vacío = respuesta completa. */
  campos: string[];
  ruta: string;
  cuerpo: string;
  respuestaEjemplo: string;
  curl: string;
  javascript: string;
}

/** Guía de consumo de UN servicio: ruta, qué escribir y qué devuelve. Se arma con el catálogo y la habilitación. */
export function construirGuiaServicio(opciones: {
  baseUrl?: string;
  codigo: string;
  campoConsulta: string;
  /** Nombre que espera el servicio (el parámetro de origen «usuario»). */
  claveConsulta?: string;
  campos: string[];
}): GuiaServicio {
  const general = construirGuia({ baseUrl: opciones.baseUrl, servicio: opciones.codigo });
  const campoConsulta = opciones.campoConsulta.trim() || "dato";
  const clave = opciones.claveConsulta?.trim() || "dato";
  const marcador = `VALOR_DE_${campoConsulta.toUpperCase().replace(/\s+/g, "_")}`;
  const campos = opciones.campos.filter((c) => c.trim() !== "");
  const ejemplo = campos.length > 0 ? campos.map((c) => `"${c}": "..."`).join(", ") : "...";

  const curl = [
    "# 1. Obtener el token de acceso (ver la guía general)",
    `curl -X POST "${general.baseUrl}${general.rutaPase}" \\`,
    '  -H "Content-Type: application/json" \\',
    `  -d '${general.cuerpoPase}'`,
    "",
    `# 2. Consultar «${opciones.codigo}» con el accessToken del paso 1. En "${clave}" va el valor de «${campoConsulta}».`,
    `curl -X POST "${general.baseUrl}${general.rutaConsulta}" \\`,
    '  -H "Authorization: Bearer $ACCESS_TOKEN" \\',
    '  -H "Content-Type: application/json" \\',
    `  -d '{"${clave}": "${marcador}"}'`,
  ].join("\n");

  const javascript = [
    `// Consulta «${opciones.codigo}». En "${clave}" va el valor de «${campoConsulta}».`,
    `const respuesta = await fetch("${general.baseUrl}${general.rutaConsulta}", {`,
    '  method: "POST",',
    "  headers: {",
    '    Authorization: "Bearer " + accessToken,',
    '    "Content-Type": "application/json",',
    "  },",
    `  body: JSON.stringify({ ${clave}: "${marcador}" }),`,
    "});",
    "const cuerpo = await respuesta.json();",
    "// «datos» llega como objeto JSON, listo para usar.",
    "const datos = cuerpo.datos;",
  ].join("\n");

  return {
    baseUrl: general.baseUrl,
    urlConfigurada: general.urlConfigurada,
    codigo: opciones.codigo,
    campoConsulta,
    claveConsulta: clave,
    campos,
    ruta: general.rutaConsulta,
    cuerpo: `{"${clave}": "<${campoConsulta}>"}`,
    respuestaEjemplo: `{"mensaje": "...", "cupoRestante": 42, "datos": {${ejemplo}}}`,
    curl,
    javascript,
  };
}

export function construirGuia(opciones: { baseUrl?: string; servicio?: string } = {}): GuiaIntegracion {
  const urlConfigurada = opciones.baseUrl !== undefined ? opciones.baseUrl !== "" : urlApiConfigurada() !== "";
  const base = (opciones.baseUrl ?? urlApiConfigurada()) || MARCADOR_URL_API;
  const servicio = opciones.servicio?.trim() || MARCADOR_SERVICIO;

  const rutaPase = "/api/v1/external/auth/token";
  const rutaConsulta = `/api/v1/external/iruc/consultas/${servicio}`;
  const cuerpoPase = '{"clientId": "TU_IDENTIFICADOR", "clientSecret": "TU_SECRETO"}';
  const cuerpoConsulta = '{"dato": "ABC123"}';
  const respuestaPase = '{"accessToken": "...", "tokenType": "Bearer", "expiresIn": 1800, "scope": "external.iruc.consultas"}';
  const respuestaExito = '{"mensaje": "...", "cupoRestante": 42, "datos": { ... }}';

  const curl = [
    "# 1. Obtener el token de acceso (válido expiresIn segundos)",
    `curl -X POST "${base}${rutaPase}" \\`,
    '  -H "Content-Type: application/json" \\',
    `  -d '${cuerpoPase}'`,
    "",
    "# 2. Consultar con el accessToken que devolvió el paso 1",
    `curl -X POST "${base}${rutaConsulta}" \\`,
    '  -H "Authorization: Bearer $ACCESS_TOKEN" \\',
    '  -H "Content-Type: application/json" \\',
    `  -d '${cuerpoConsulta}'`,
  ].join("\n");

  const javascript = [
    `const BASE = "${base}";`,
    "",
    "// 1. Obtener el token de acceso",
    `const respuestaToken = await fetch(BASE + "${rutaPase}", {`,
    '  method: "POST",',
    '  headers: { "Content-Type": "application/json" },',
    '  body: JSON.stringify({ clientId: "TU_IDENTIFICADOR", clientSecret: "TU_SECRETO" }),',
    "});",
    "const { accessToken } = await respuestaToken.json();",
    "",
    "// 2. Consultar",
    `const respuesta = await fetch(BASE + "${rutaConsulta}", {`,
    '  method: "POST",',
    "  headers: {",
    '    Authorization: "Bearer " + accessToken,',
    '    "Content-Type": "application/json",',
    "  },",
    '  body: JSON.stringify({ dato: "ABC123" }),',
    "});",
    "const datos = await respuesta.json();",
  ].join("\n");

  return {
    baseUrl: base,
    urlConfigurada,
    servicio,
    pasos: [
      "Crea un cliente de API en esta pantalla y guarda su identificador y su secreto. El secreto solo se muestra una vez.",
      "Obtén un token de acceso con el identificador y el secreto. El token vence a los expiresIn segundos; solicita uno nuevo cuando venza.",
      "Consulta con el token en el encabezado Authorization. Cada consulta descuenta cupo de la compañía y queda en el historial como «Integración (API)».",
    ],
    rutaPase,
    rutaConsulta,
    cuerpoPase,
    respuestaPase,
    cuerpoConsulta,
    respuestaExito,
    respuestas: [
      { codigo: "200", significado: "Consulta hecha. Trae mensaje, cupoRestante y datos del servicio." },
      { codigo: "400", significado: "Falta el campo dato o el cuerpo no es JSON válido." },
      { codigo: "403", significado: "El token no está asociado a una compañía." },
      { codigo: "404", significado: "El servicio no está habilitado para la compañía." },
      { codigo: "409 sin_credencial", significado: "El proveedor de este servicio no tiene credencial configurada." },
      { codigo: "409 cupo_agotado", significado: "La compañía no tiene cupo para este servicio." },
      { codigo: "502", significado: "El proveedor falló. No se descuenta cupo; puedes reintentar." },
      { codigo: "401", significado: "El token venció o no es válido. Solicita uno nuevo." },
    ],
    curl,
    javascript,
  };
}
