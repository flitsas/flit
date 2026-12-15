// Respuesta de la fuente en español (HU #14087, página del detalle en pestaña nueva). La API no cambia: este módulo decide qué
// claves de `respuesta_fuente` (proto-JSON de los *Response de core-consultas) o del `resultado` resumido se pintan, cómo se
// llaman en pantalla y cómo se leen sus valores internos. Cubre todos los campos de los mensajes de respuesta de
// contracts/proto/flit/consultas/v1 (runt_intempo, resultado, certificaciones y ConsultarAvaluosResponse) y los del resumen
// del DTO de detalle; el test de contrato (etiquetasRespuesta.test.ts) falla si aparece un campo nuevo sin traducir.

import { formatearPesos } from "@/lib/tablero/detalle";

type Objeto = Record<string, unknown>;

const esObjeto = (v: unknown): v is Objeto => v !== null && typeof v === "object" && !Array.isArray(v);

/**
 * Auditoría del proveedor y campos internos: nunca se pintan, en ningún nivel. Además se ocultan todos los `id_*` (internos del
 * RUNT), `campos` cuando es la lista de ResultadoConsulta, `resultado` cuando no es objeto (enum del RUNT Intempo) y, dentro de
 * los chequeos, `clave` y `fuente`.
 */
export const CLAVES_OCULTAS: ReadonlySet<string> = new Set([
  "proveedor",
  "semaforo",
  "desde_cache",
  "consultado_en",
  "respuesta_cruda",
  "http_status",
  "duracion_ms",
  "errores",
  "tipo_error",
  "mensaje_error",
  "serial_version_uid",
  "serialVersionUID",
  "id",
  "id_tipo_documento",
  "id_departamento",
  "id_ciudad",
  "id_prenda",
  "id_vehiculo_prenda",
  "signature",
  "firma",
  "hash",
]);

/** Ocultas solo dentro de un chequeo de ResultadoConsulta. */
export const CLAVES_OCULTAS_EN_CHEQUEOS: ReadonlySet<string> = new Set(["clave", "fuente"]);

/**
 * Objetos que se aplanan (su contenido sale directo en el padre): `resultado` (ResultadoConsulta que envuelven Conductor, Multas
 * y RUES) y el mapa libre `campos` de AccidenteIntempo. Si no son objeto, se ocultan.
 */
export const CLAVES_APLANADAS: ReadonlySet<string> = new Set(["resultado", "campos"]);

/** Nombres de campo en español (snake_case del .proto y json_name explícitos). */
export const ETIQUETAS_RESPUESTA: Readonly<Record<string, string>> = {
  // Genéricos y del resumen del DTO de detalle
  placa: "Placa",
  vin: "VIN",
  servicio: "Servicio",
  clase: "Clase",
  organismo: "Organismo",
  propietarios: "Propietarios",
  locatarios: "Locatarios",
  tipo_documento: "Tipo de documento",
  tipo_propiedad: "Tipo de propiedad",
  numero_documento: "Número de documento",
  cantidad_comparendos: "Cantidad de comparendos",
  comparendos: "Comparendos",
  comparendos_truncados: "Comparendos recortados",
  numero: "Número",
  fecha: "Fecha",
  valor: "Valor",
  estado: "Estado",
  sin_valor_comercial: "Sin valor comercial",
  valor_sugerido: "Valor sugerido",
  fuente_principal: "Fuente principal",
  fuentes: "Fuentes",
  fuente: "Fuente",
  muestras: "Muestras",
  monto_total: "Monto total",
  tiene_deuda: "Tiene deuda",
  intereses_mora: "Intereses de mora",
  sanciones: "Sanciones",
  avaluo_comercial: "Avalúo comercial",
  ultimo_pago: "Último pago",
  liquidacion_consolidada_id: "Liquidación consolidada",
  tiene_liquidacion_consolidada: "Tiene liquidación consolidada",
  tiene_paz_y_salvo: "Tiene paz y salvo",
  tiene_liquidacion: "Tiene liquidación",
  referencia_pago: "Referencia de pago",
  periodo_certificacion: "Periodo de certificación",
  fecha_consulta: "Fecha de consulta",
  fecha_consulta_proveedor: "Fecha de consulta",
  dato_parcial: "Dato parcial",
  vigencias: "Vigencias",
  anio: "Año",
  pagada: "Pagada",
  inscrito: "Inscrito",
  estado_conductor: "Estado del conductor",
  licencias: "Licencias",
  organismo_expide: "Organismo que expide",
  suspension_desde: "Suspensión desde",
  suspension_hasta: "Suspensión hasta",
  tiene_multas: "Tiene multas",
  paz_y_salvo: "Paz y salvo",
  certificados_aptitud: "Certificados de aptitud",
  solicitudes_conductor: "Trámites del conductor",
  tramite: "Trámite",
  estado_solicitud: "Estado de la solicitud",
  estado_tramite: "Estado del trámite",
  registro: "Registro",
  total_general: "Total general",
  total_por_pagar: "Total por pagar",
  valor_pagar: "Valor a pagar",
  acuerdos_pago: "Acuerdos de pago",
  cuotas_abonadas: "Cuotas abonadas",
  cuotas_pendientes: "Cuotas pendientes",
  pendiente: "Pendiente",
  codigos: "Códigos",
  categoria: "Categoría",
  vigente_hasta: "Vigente hasta",
  encontrada: "Encontrada",
  estado_matricula: "Estado de la matrícula",
  ultima_renovacion: "Última renovación",
  persona: "Persona",
  nombre: "Nombre",
  nombre_completo: "Nombre completo",
  departamento: "Departamento",
  municipio: "Municipio",
  ciudad: "Ciudad",
  direccion: "Dirección",
  direcciones: "Direcciones",
  mensaje: "Mensaje",
  // RUNT Intempo: ConsultarVehiculoIntempoResponse, ErrorIntempo y VehiculoIntempo
  vehiculo: "Vehículo",
  code: "Código",
  description: "Descripción",
  plate: "Placa",
  document_type: "Tipo de documento",
  document_number: "Número de documento",
  informacion_general: "Información general",
  datos_tecnicos: "Datos técnicos",
  soat: "SOAT",
  tecno_mecanica: "Revisión técnico-mecánica",
  garantias_favor_de: "Garantías a favor de",
  garantias_mobiliarias: "Garantías mobiliarias",
  informacion_blindaje: "Información de blindaje",
  limitacion_propiedad: "Limitaciones a la propiedad",
  normalizacion_saneamiento: "Normalización y saneamiento",
  polizas_responsabilidad_civil: "Pólizas de responsabilidad civil",
  solicitudes: "Solicitudes",
  tarjeta_operacion: "Tarjeta de operación",
  propietarios_actuales: "Propietarios actuales",
  historico_propietarios: "Histórico de propietarios",
  owner: "Propietarios",
  lessee: "Locatarios",
  accident_rate: "Siniestralidad",
  infracciones: "Infracciones",
  // InformacionGeneralIntempo
  cilidraje: "Cilindraje",
  clase_vehiculo: "Clase de vehículo",
  clasificacion: "Clasificación",
  color: "Color",
  linea: "Línea",
  marca: "Marca",
  modelo: "Modelo",
  fecha_matricula: "Fecha de matrícula",
  no_chasis: "N.º de chasis",
  no_licencia_transito: "N.º de licencia de tránsito",
  no_motor: "N.º de motor",
  no_placa: "N.º de placa",
  no_vin: "N.º de VIN",
  organismo_transito: "Organismo de tránsito",
  puertas: "Puertas",
  tipo_carroceria: "Tipo de carrocería",
  tipo_combustible: "Tipo de combustible",
  tipo_servicio: "Tipo de servicio",
  es_regrabado_chasis: "Chasis regrabado",
  es_regrabado_motor: "Motor regrabado",
  es_regrabado_serie: "Serie regrabada",
  es_regrabado_vin: "VIN regrabado",
  prendas: "Prendas",
  tiene_gravamenes: "Tiene gravámenes",
  repotenciado: "Repotenciado",
  clasico_antiguo: "Clásico o antiguo",
  estado_del_vehiculo: "Estado del vehículo",
  mostrar_solicitudes: "Mostrar solicitudes",
  seguridad_estado: "Seguridad del Estado",
  tarjeta_servicio: "Tarjeta de servicio",
  ver_valida_dian: "Ver validación DIAN",
  verValidaDIAN: "Ver validación DIAN",
  validacion_dian: "Validación DIAN",
  validacionDIAN: "Validación DIAN",
  tiene_lt_importacion: "Tiene licencia de tránsito de importación",
  tieneLTImportacion: "Tiene licencia de tránsito de importación",
  // DatosTecnicosIntempo
  capacidad_carga: "Capacidad de carga",
  no_ejes: "N.º de ejes",
  peso_bruto_vehicular: "Peso bruto vehicular",
  pasajeros_sentados: "Pasajeros sentados",
  alto: "Alto",
  ancho: "Ancho",
  largo: "Largo",
  rodaje: "Rodaje",
  // SoatIntempo y TecnoMecanicaIntempo
  no_poliza: "N.º de póliza",
  fecha_expedicion: "Fecha de expedición",
  fecha_vigencia: "Fecha de vigencia",
  fecha_vencimiento: "Fecha de vencimiento",
  entidad_expide_soat: "Entidad que expide el SOAT",
  nro_certificado: "N.º de certificado",
  tipo_revision: "Tipo de revisión",
  fecha_vigente: "Vigente hasta",
  cda_expide: "CDA que expide",
  vigente: "Vigente",
  numero_placa: "Número de placa",
  informacion_consistente: "Información consistente",
  url: "URL",
  // Garantías
  tipo_documento_acreedor: "Tipo de documento del acreedor",
  numero_documento_acreedor: "Número de documento del acreedor",
  acreedor: "Acreedor",
  fecha_inscripcion: "Fecha de inscripción",
  confecamaras: "Confecámaras",
  fecha_registro: "Fecha de registro",
  tipo_documento_entidad: "Tipo de documento de la entidad",
  numero_documento_entidad: "Número de documento de la entidad",
  entidad: "Entidad",
  // InformacionBlindajeIntempo
  blindado: "Blindado",
  nivel_blindaje: "Nivel de blindaje",
  nivel_blindaje_numero: "Número del nivel de blindaje",
  fecha_blindaje: "Fecha de blindaje",
  numero_resolucion: "Número de resolución",
  tipo_blindaje_nombre: "Tipo de blindaje",
  fecha_expedicion_certificado: "Fecha de expedición del certificado",
  fecha_expedicion_certificado_formato_ws: "Fecha de expedición del certificado (formato del servicio)",
  fechaExpedicionCertificadoFormatoWS: "Fecha de expedición del certificado (formato del servicio)",
  autorizacion: "Autorización",
  // LimitacionPropiedadIntempo y TarjetaOperacionIntempo
  tipo_limitacion: "Tipo de limitación",
  no_documento: "N.º de documento",
  entidad_juridica: "Entidad jurídica",
  tipo_documento_demandante: "Tipo de documento del demandante",
  no_documento_demandante: "N.º de documento del demandante",
  fecha_radicacion: "Fecha de radicación",
  modalidad_servicio: "Modalidad de servicio",
  // Propietarios, direcciones, locatarios e histórico
  detalle_propiedad: "Detalle de la propiedad",
  telefono: "Teléfono",
  email: "Correo electrónico",
  fecha_actualizacion: "Fecha de actualización",
  tipo: "Tipo",
  tdoc: "Tipo de documento",
  ndoc: "Número de documento",
  nombre_razon_social: "Nombre o razón social",
  nombre_completo_propietario: "Nombre completo del propietario",
  fecha_inicio_propiedad: "Fecha de inicio de la propiedad",
  // PersonaIntempo
  name: "Nombre",
  first_name: "Primer nombre",
  second_name: "Segundo nombre",
  first_last_name: "Primer apellido",
  second_last_name: "Segundo apellido",
  lessee_type: "Tipo de locatario",
  // InfraccionIntempo
  nro_comparendo: "N.º de comparendo",
  infraccion: "Infracción",
  descripcion: "Descripción",
  valor_infraccion: "Valor de la infracción",
  reporta_fuga: "Reporta fuga",
  accidente: "Accidente",
  secretaria_transito: "Secretaría de tránsito",
  // ResultadoConsulta, Chequeo, Comparendo, Dato y Avaluo
  chequeos: "Chequeos",
  certificaciones: "Certificaciones",
  etiqueta: "Etiqueta",
  datos: "Datos",
  avaluos: "Avalúos",
  // Certificaciones
  rtm: "RTM",
  matriculas_mercantiles: "Matrículas mercantiles",
  numero_poliza: "Número de póliza",
  aseguradora: "Aseguradora",
  expedicion: "Expedición",
  vigente_desde: "Vigente desde",
  numero_certificado: "Número de certificado",
  cda: "CDA",
  nit: "NIT",
  razon_social: "Razón social",
  numero_matricula: "Número de matrícula",
  matriculada_en: "Matriculada en",
  renovada_en: "Renovada en",
  camara_comercio: "Cámara de comercio",
  representantes_legales: "Representantes legales",
  cargo: "Cargo",
  facultades: "Facultades",
  crudo: "Texto original",
};

/** Valores internos (enums del .proto) en español; el resto de textos de la fuente se queda tal cual. */
const VALORES: Readonly<Record<string, string>> = {
  SEMAFORO_UNSPECIFIED: "Sin especificar",
  SEMAFORO_VERDE: "Verde",
  SEMAFORO_AMARILLO: "Amarillo",
  SEMAFORO_ROJO: "Rojo",
  ESTADO_CHEQUEO_UNSPECIFIED: "Sin especificar",
  ESTADO_CHEQUEO_OK: "OK",
  ESTADO_CHEQUEO_WARN: "Advertencia",
  ESTADO_CHEQUEO_FAIL: "Falla",
  ESTADO_CHEQUEO_UNKNOWN: "Desconocido",
  ESTADO_CHEQUEO_ERROR: "Error",
  ESTADO_AVALUO_UNSPECIFIED: "Sin especificar",
  ESTADO_AVALUO_OK: "OK",
  ESTADO_AVALUO_SIN_DATOS: "Sin datos",
  ESTADO_AVALUO_ERROR: "Error",
  RESULTADO_RUNT_INTEMPO_UNSPECIFIED: "Sin especificar",
  RESULTADO_RUNT_INTEMPO_ENCONTRADO: "Encontrado",
  RESULTADO_RUNT_INTEMPO_NO_ENCONTRADO: "No encontrado",
  RESULTADO_RUNT_INTEMPO_ERROR: "Error",
  TIPO_ERROR_FUENTE_UNSPECIFIED: "Sin error",
  TIPO_ERROR_FUENTE_TIMEOUT: "Tiempo de espera agotado",
  TIPO_ERROR_FUENTE_HTTP_NO_EXITOSO: "Respuesta HTTP no exitosa",
  TIPO_ERROR_FUENTE_SOAP_FAULT: "Falla SOAP",
  TIPO_ERROR_FUENTE_RESPUESTA_INVALIDA: "Respuesta inválida",
  TIPO_ERROR_FUENTE_RED: "Error de red",
  TIPO_ERROR_FUENTE_AUTENTICACION: "Credenciales rechazadas",
  TIPO_ERROR_FUENTE_ESTADO_NO_OK: "Estado no OK",
  TIPO_ERROR_FUENTE_EXCEPCION: "Excepción",
  VIGENCIA_UNSPECIFIED: "Sin especificar",
  VIGENCIA_VIGENTE: "Vigente",
  VIGENCIA_VENCIDO: "Vencido",
  VIGENCIA_NO_APLICA: "No aplica",
};

/**
 * Valor propio de un diccionario por clave. Las claves llegan del proveedor o de la respuesta (`constructor`, `toString`,
 * `__proto__`…), así que el lookup no puede heredar de Object.prototype.
 */
function propio(diccionario: Readonly<Record<string, string>>, clave: string): string | undefined {
  return Object.hasOwn(diccionario, clave) ? diccionario[clave] : undefined;
}

/** Texto de un valor: Sí/No, «—» para vacío o null, «Sin registros» para listas vacías, enums traducidos; el resto tal cual. */
export function textoValor(v: unknown): string {
  if (v === null || v === undefined || v === "") return "—";
  if (v === true) return "Sí";
  if (v === false) return "No";
  if (Array.isArray(v)) return v.length === 0 ? "Sin registros" : v.map(textoValor).join(", ");
  if (typeof v === "string") return sinMarcaComercial(propio(VALORES, v) ?? v);
  if (typeof v === "object") return Object.keys(v).length === 0 ? "Sin registros" : JSON.stringify(v);
  return String(v);
}

/**
 * Claves que son pesos colombianos en cualquier objeto (impuesto, avalúo, SIMIT de vehículo, propietario y locatario,
 * y el JSON del proveedor). `valor` a secas no entra: en los chequeos es un dato libre.
 */
const CLAVES_PESOS: ReadonlySet<string> = new Set([
  "monto_total",
  "montoTotal",
  "intereses_mora",
  "interesesMora",
  "sanciones",
  "avaluo",
  "avaluo_comercial",
  "avaluoComercial",
  "appraisal",
  "valor_sugerido",
  "valorSugerido",
  "total_general",
  "totalGeneral",
  "total_por_pagar",
  "totalMultasPagar",
  "totalPagar",
  "valor_pagar",
  "valorPagar",
  "valor_capital",
  "valorCapital",
  "valor_adicional",
  "valorAdicional",
  "valor_total",
  "valorTotal",
  "valor_infraccion",
  "valorInfraccion",
  "valor_gestion",
  "valorGestion",
  "valor_intereses",
  "valorIntereses",
  "valor_descuento_capital",
  "valorDescuentoCapital",
  "valor_descuento_intereses",
  "valorDescuentoIntereses",
  "valor_descuento_pronto_pago",
  "valorDescuentoProntoPago",
  "valor_acuerdo",
  "valorAcuerdo",
  "pendiente",
]);

/** Listas cuyo campo `valor` es un monto (vigencia, comparendo, resolución, fuente de avalúo, último pago). */
const PADRES_VALOR_PESOS: ReadonlySet<string> = new Set([
  "vigencias",
  "ultimo_pago",
  "comparendos",
  "resoluciones",
  "fuentes",
  "multas",
  "infracciones",
  "acuerdos_pago",
]);

const esMonto = (clave: string, padre?: string) =>
  CLAVES_PESOS.has(clave) || (clave === "valor" && padre !== undefined && PADRES_VALOR_PESOS.has(padre));

/**
 * Igual que `textoValor`, y los montos en COP («$ 461.000»). Un número que no es dinero (año, cuotas, muestras) sigue plano.
 * El `valor` de un chequeo (`datos`) no se toca.
 */
export function textoValorDe(valor: unknown, clave?: string, padre?: string): string {
  if (clave && esMonto(clave, padre) && (typeof valor === "number" || typeof valor === "string") && valor !== "") {
    const numero = typeof valor === "number" ? valor : Number(valor);
    if (Number.isFinite(numero)) return formatearPesos(numero);
  }
  return textoValor(valor);
}

/** Quita el nombre del integrador. Si no queda texto útil, «—». */
function sinMarcaComercial(texto: string): string {
  if (!/verifik|intempo|kyverum/i.test(texto)) return texto;
  const limpio = texto
    .replace(/certified by\s*/gi, "")
    .replace(/verifik(?:\.co)?|intempo|kyverum/gi, "")
    .replace(/\s{2,}/g, " ")
    .replace(/^[\s.,;:-]+|[\s.,;:-]+$/g, "")
    .trim();
  return limpio || "—";
}

type LicenciaVisible = {
  numero: string | null;
  categoria: string | null;
  estado: string | null;
  vigente_hasta: string | null;
  fecha_expedicion?: string | null;
  organismo_expide?: string | null;
  restricciones?: string | null;
  suspension_desde?: string | null;
  suspension_hasta?: string | null;
};

const textoLibre = (valor: unknown): string | null => {
  if (typeof valor === "string" && valor.trim()) return valor.trim();
  if (typeof valor === "number") return String(valor);
  if (Array.isArray(valor)) {
    const partes = valor.map(textoLibre).filter((v): v is string => Boolean(v));
    return partes.length > 0 ? partes.join(", ") : null;
  }
  return null;
};

const complementoLicencia = (licencia: Record<string, unknown>) => ({
  fecha_expedicion: textoDe(licencia, ["fechaExpedicion", "expeditionDate", "fecha_expedicion"]),
  organismo_expide: textoDe(licencia, ["otExpide", "organismo", "authorityTransit", "organismo_expide"]),
  restricciones: textoLibre(licencia.restricciones ?? licencia.restrictions),
  suspension_desde: textoDe(licencia, ["startDateSuspension", "suspension_desde"]),
  suspension_hasta: textoDe(licencia, ["endDateSuspension", "suspension_hasta"]),
});

const textoDe = (objeto: Record<string, unknown>, claves: string[]): string | null => {
  for (const clave of claves) {
    const valor = objeto[clave];
    if (typeof valor === "string" && valor.trim()) return valor.trim();
  }
  return null;
};

/** Licencias del JSON del conductor, sin el resto del cuerpo del integrador. */
export function licenciasDesdeProveedor(proveedor: unknown): LicenciaVisible[] {
  if (proveedor === null || typeof proveedor !== "object") return [];
  const raiz = proveedor as Record<string, unknown>;
  const data = raiz.data;
  const anidado = data !== null && typeof data === "object" ? (data as Record<string, unknown>) : undefined;
  const lista = [raiz.licencias, raiz.licenses, anidado?.licencias, anidado?.licenses].find(Array.isArray);
  if (!lista) return [];
  const filas: LicenciaVisible[] = [];
  for (const item of lista) {
    if (item === null || typeof item !== "object") continue;
    const licencia = item as Record<string, unknown>;
    const numero = textoDe(licencia, ["numeroLicencia", "licenceNumber", "numero", "numero_licencia"]);
    const estado = textoDe(licencia, ["estadoLicencia", "status", "estado"]);
    const detalle = licencia.detalleLicencia ?? licencia.detalle_licencia;
    if (Array.isArray(detalle) && detalle.length > 0) {
      for (const categoria of detalle) {
        if (categoria === null || typeof categoria !== "object") continue;
        const cat = categoria as Record<string, unknown>;
        const nombre = textoDe(cat, ["categoria", "category"]);
        const hasta = textoDe(cat, ["fechaVencimiento", "dueDate", "vigente_hasta", "vigenteHasta"]);
        if (nombre || numero) filas.push({ ...complementoLicencia(licencia), numero, categoria: nombre, estado, vigente_hasta: hasta });
      }
    } else {
      const nombre = textoDe(licencia, ["categoria", "category"]);
      const hasta = textoDe(licencia, ["fechaVencimiento", "dueDate", "vigente_hasta", "vigenteHasta"]);
      if (nombre || numero || estado) filas.push({ ...complementoLicencia(licencia), numero, categoria: nombre, estado, vigente_hasta: hasta });
    }
  }
  return filas;
}

const dataDe = (proveedor: unknown): Record<string, unknown> | null => {
  if (proveedor === null || typeof proveedor !== "object" || Array.isArray(proveedor)) return null;
  const raiz = proveedor as Record<string, unknown>;
  const data = raiz.data;
  return data !== null && typeof data === "object" && !Array.isArray(data) ? (data as Record<string, unknown>) : raiz;
};

const filasDe = (valor: unknown): Record<string, unknown>[] =>
  Array.isArray(valor) ? valor.filter((v): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v)) : [];

/**
 * Campos útiles del cuerpo del proveedor que el resumen no trae. Sin nombres, sin documento y sin la firma del integrador.
 */
export function complementoProveedor(proveedor: unknown): Record<string, unknown> {
  const data = dataDe(proveedor);
  if (!data) return {};
  const salida: Record<string, unknown> = {};
  const inscripcion = textoDe(data, ["inscriptionDate", "fechaInscripcion", "fecha_inscripcion"]);
  if (inscripcion) salida.fecha_inscripcion = inscripcion;
  const infracciones = data.infractions ?? data.infracciones;
  if (infracciones !== null && typeof infracciones === "object" && !Array.isArray(infracciones)) {
    const inf = infracciones as Record<string, unknown>;
    const tiene = textoDe(inf, ["tieneMultas", "tiene_multas"]);
    const paz = textoDe(inf, ["nroPazYSalvo", "nro_paz_y_salvo"]);
    if (tiene) salida.tiene_multas = tiene;
    if (paz) salida.paz_y_salvo = paz;
  }
  const certificados = filasDe(data.aptitudeCertificates ?? data.certificadosAptitud).map((c) => ({
    categoria: textoDe(c, ["categoria", "category"]),
    estado: textoDe(c, ["estadoDocumento", "estado"]),
    fecha_expedicion: textoDe(c, ["fechaExpedicion"]),
    vigente_hasta: textoDe(c, ["fechaVencimiento"]),
    tipo: textoDe(c, ["tipoCertificado", "tipo"]),
    numero: textoLibre(c.numeroCertificadoAptitud ?? c.numero),
    entidad: textoDe(c, ["nombreCea", "entidad"]),
  })).filter((c) => c.categoria || c.numero || c.tipo);
  if (certificados.length > 0) salida.certificados_aptitud = certificados;
  const solicitudes = filasDe(data.requests ?? data.solicitudes).map((s) => ({
    tramite: textoDe(s, ["nombreTramite", "tramite"]),
    estado_solicitud: textoDe(s, ["estadoSolicitud"]),
    estado_tramite: textoDe(s, ["estadoTramite"]),
    fecha: textoDe(s, ["fechaSolicitud", "fecha"]),
    entidad: textoDe(s, ["entidad"]),
    registro: textoDe(s, ["registro"]),
  })).filter((s) => s.tramite || s.entidad);
  if (solicitudes.length > 0) salida.solicitudes_conductor = solicitudes;
  const total = textoDe(data, ["totalGeneral", "total_general"]);
  const porPagar = textoDe(data, ["totalMultasPagar", "total_por_pagar"]);
  if (total) salida.total_general = total;
  if (porPagar) salida.total_por_pagar = porPagar;
  if (typeof data.pazSalvo === "boolean") salida.paz_y_salvo = data.pazSalvo ? "Sí" : "No";
  if (typeof data.suspendida === "boolean") salida.suspendida = data.suspendida ? "Sí" : "No";
  if (typeof data.cancelada === "boolean") salida.cancelada = data.cancelada ? "Sí" : "No";
  const multas = filasDe(data.multas).map((m) => ({
    numero: textoDe(m, ["numeroComparendo", "numero"]),
    fecha: textoDe(m, ["fechaComparendo", "fecha"]),
    valor: textoDe(m, ["valor"]),
    valor_pagar: textoDe(m, ["valorPagar"]),
    estado_cartera: textoDe(m, ["estadoCartera", "estado"]),
    organismo: textoDe(m, ["organismoTransito", "organismo"]),
    codigos: filasDe(m.infracciones).map((i) => textoDe(i, ["codigoInfraccion"])).filter(Boolean).join(", ") || null,
  })).filter((m) => m.numero || m.valor || m.estado_cartera);
  if (multas.length > 0) salida.multas = multas;
  const acuerdos = filasDe(data.acuerdosPago).map((a) => ({
    estado: textoDe(a, ["estado"]),
    cuotas_abonadas: textoDe(a, ["cantCuotasAbonadas"]),
    cuotas_pendientes: textoDe(a, ["cantCuotasPendientes"]),
    pendiente: textoDe(a, ["pendiente"]),
    fecha: textoDe(a, ["fechaResolucion", "fecha"]),
    organismo: textoDe(a, ["organismoTransito", "organismo"]),
  })).filter((a) => a.estado || a.pendiente);
  if (acuerdos.length > 0) salida.acuerdos_pago = acuerdos;
  return salida;
}

/** «numero_de_siniestros» / «fechaUltimoReporte» → «Numero de siniestros» / «Fecha ultimo reporte». */
function humanizar(clave: string): string {
  const texto = clave
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/[_-]+/g, " ")
    .trim()
    .toLowerCase();
  return texto ? texto[0].toUpperCase() + texto.slice(1) : clave;
}

/** Nombre en español de un campo; si no está en el diccionario (p. ej. claves libres de un mapa), humanizado. */
export function etiquetaCampo(clave: string): string {
  return propio(ETIQUETAS_RESPUESTA, clave) ?? humanizar(clave);
}

const oculta = (clave: string, enChequeo: boolean) =>
  CLAVES_OCULTAS.has(clave)
  || clave === "fuente_principal"
  || clave === "fuente"
  || clave.startsWith("id_")
  || (enChequeo && CLAVES_OCULTAS_EN_CHEQUEOS.has(clave));

/**
 * Pares [clave, valor] que se pintan de un objeto de la respuesta, en orden: sin las claves ocultas y con `resultado` y
 * `campos` aplanados cuando son objeto (ocultos si no). Una clave repetida tras aplanar se queda con la primera aparición.
 */
export function camposVisibles(objeto: Objeto, enChequeo = false): [string, unknown][] {
  const salida = new Map<string, unknown>();
  const agregar = (o: Objeto) => {
    for (const [clave, valor] of Object.entries(o)) {
      if (oculta(clave, enChequeo)) continue;
      if (CLAVES_APLANADAS.has(clave)) {
        if (esObjeto(valor)) agregar(valor);
        continue;
      }
      if (!salida.has(clave)) salida.set(clave, valor);
    }
  };
  agregar(objeto);
  return [...salida];
}

// Respuesta íntegra del proveedor (HU #14154: RUNT de persona y RUES de empresa). Aquí no se oculta ni se aplana nada: el
// renderizador recorre el JSON tal cual (Object.entries), con ids internos, firma y campos técnicos. Solo cambia cómo se
// llaman las claves en pantalla (español si se conocen; el nombre original si no) y cómo se lee un valor vacío.

/** Nombres en español de las claves del JSON de los proveedores de RUNT persona (conductor) y RUES (camelCase). */
export const ETIQUETAS_PROVEEDOR: Readonly<Record<string, string>> = {
  // Comunes y técnicos
  ok: "OK",
  message: "Mensaje",
  observaciones: "Observaciones",
  metadatos: "Metadatos",
  http_status: "Estado HTTP",
  duracion_ms: "Duración (ms)",
  signature: "Firma",
  hash: "Hash",
  dateTime: "Fecha y hora",
  data: "Datos",
  // RUNT de persona (conductor)
  identidad: "Identidad",
  persona: "Persona",
  tipoDocumento: "Tipo de documento",
  documento: "Documento",
  nombres: "Nombres",
  apellidos: "Apellidos",
  nombreCompleto: "Nombre completo",
  primerNombre: "Primer nombre",
  segundoNombre: "Segundo nombre",
  primerApellido: "Primer apellido",
  segundoApellido: "Segundo apellido",
  estadoPersona: "Estado de la persona",
  estadoConductor: "Estado del conductor",
  nroPazYSalvo: "N.º de paz y salvo",
  tieneLicencias: "Tiene licencias",
  tieneMultas: "Tiene multas",
  licencias: "Licencias",
  detalleLicencia: "Detalle de la licencia",
  numeroLicencia: "Número de licencia",
  estadoLicencia: "Estado de la licencia",
  fechaExpedicion: "Fecha de expedición",
  fechaVencimiento: "Fecha de vencimiento",
  restricciones: "Restricciones",
  restricciones_generales: "Restricciones generales",
  multas: "Multas",
  // RUES de empresa
  commercialRegistry: "Registro mercantil",
  NIT: "NIT",
  businessName: "Razón social",
  acronym: "Sigla",
  registrationStatus: "Estado de la matrícula",
  registrationNumber: "Número de matrícula",
  chamberCommerce: "Cámara de comercio",
  chamberCity: "Ciudad de la cámara",
  chamberDepartment: "Departamento de la cámara",
  idRm: "Id del registro mercantil",
  enrollmentDate: "Fecha de matrícula",
  lastRenewedYear: "Último año renovado",
  renewalDate: "Fecha de renovación",
  commercialAddress: "Dirección comercial",
  companyLocation: "Ubicación de la empresa",
  organizationType: "Tipo de organización",
  companyType: "Tipo de sociedad",
  lastUpdatedDate: "Fecha de última actualización",
  reasonForCancellation: "Motivo de cancelación",
  economicActivities: "Actividades económicas",
  category: "Categoría",
  legalRepresentatives: "Representantes legales",
  documentType: "Tipo de documento",
  documentNumber: "Número de documento",
  position: "Cargo",
  faculty: "Facultades",
  // SIMIT (HU #14184): Verifik, Kyverum (mismo cuerpo plano) y la fuente interna de comparendos.
  id: "Id",
  acuerdosPago: "Acuerdos de pago",
  cancelada: "Cancelada",
  cantAcuerdosPagar: "Cantidad de acuerdos por pagar",
  cantMultasPagar: "Cantidad de multas por pagar",
  cursos: "Cursos",
  fechaDesdeCancelSuspen: "Fecha desde cancelación o suspensión",
  fechaHastaSuspencion: "Fecha hasta suspensión",
  mensajeValidacionPagoPlaca: "Mensaje de validación de pago por placa",
  organismoTransitoCancelSuspen: "Organismo de tránsito de cancelación o suspensión",
  paramEntradaPlaca: "Consulta por placa",
  pazSalvo: "Paz y salvo",
  personasMismoDocumento: "Personas con el mismo documento",
  resoluciones: "Resoluciones",
  suspendida: "Suspendida",
  totalAcuerdosPagar: "Total de acuerdos por pagar",
  totalAp: "Total de acuerdos de pago",
  totalGeneral: "Total general",
  totalMultas: "Total de multas",
  totalMultasPagar: "Total de multas por pagar",
  cisa: "CISA",
  comparendo: "Comparendo",
  comparendoElectronico: "Comparendo electrónico",
  comparendosElectronicos: "Comparendos electrónicos",
  consecutivoComparendo: "Consecutivo del comparendo",
  contieneInfraccionesEmbriaguez: "Contiene infracciones de embriaguez",
  contieneInfraccionesHG: "Contiene infracciones de homicidio o graves",
  estadoCartera: "Estado de cartera",
  estadoComparendo: "Estado del comparendo",
  estadoPago: "Estado de pago",
  fechaCoactivo: "Fecha de coactivo",
  fechaComparendo: "Fecha del comparendo",
  fechaHasta: "Fecha hasta",
  fechaNotificacion: "Fecha de notificación",
  fechaResolucion: "Fecha de resolución",
  idDepartamento: "Id del departamento",
  idEstadoCartera: "Id del estado de cartera",
  idEstadoComparendo: "Id del estado del comparendo",
  idOrganismoTransito: "Id del organismo de tránsito",
  idResolucion: "Id de la resolución",
  idTipoResolucion: "Id del tipo de resolución",
  impreso: "Impreso",
  infractor: "Infractor",
  liquidacionCoactivoParam18: "Liquidación de coactivo (parámetro 18)",
  liquidarIncumpApParam135: "Liquidar incumplimiento de acuerdo (parámetro 135)",
  nroCoactivo: "N.º de coactivo",
  numeroComparendo: "Número de comparendo",
  numeroResolucion: "Número de resolución",
  organismoTransito: "Organismo de tránsito",
  permiteSuscribirAp: "Permite suscribir acuerdo de pago",
  polca: "POLCA",
  porcentajeDescuentoCapital: "Porcentaje de descuento de capital",
  porcentajeDescuentoIntereses: "Porcentaje de descuento de intereses",
  poseeCurso: "Posee curso",
  proyeccion: "Proyección",
  referenciaPago: "Referencia de pago",
  renuencia: "Renuencia",
  tutor: "Tutor",
  valorDescuentoCapital: "Valor de descuento de capital",
  valorDescuentoIntereses: "Valor de descuento de intereses",
  valorDescuentoProntoPago: "Valor de descuento por pronto pago",
  valorGestion: "Valor de gestión",
  valorIntereses: "Valor de intereses",
  valorPagar: "Valor a pagar",
  codigoInfraccion: "Código de infracción",
  descripcionInfraccion: "Descripción de la infracción",
  valorInfraccion: "Valor de la infracción",
  apellido: "Apellido",
  numeroDocumento: "Número de documento",
  idTipoDocumento: "Id del tipo de documento",
  numeroMulta: "Número de multa",
  fechaCurso: "Fecha del curso",
  numeroCurso: "Número de curso",
  ciudadRealizacion: "Ciudad de realización",
  centroInstruccion: "Centro de instrucción",
  certificado: "Certificado",
  resolucion: "Resolución",
  valorAcuerdo: "Valor del acuerdo",
  pendiente: "Pendiente",
  totalPagar: "Total a pagar",
  secretaria: "Secretaría",
};

/** Nombre de una clave de la respuesta del proveedor: en español si se conoce; si no, el nombre original (nunca se descarta). */
export function etiquetaCampoProveedor(clave: string): string {
  return propio(ETIQUETAS_PROVEEDOR, clave) ?? propio(ETIQUETAS_RESPUESTA, clave) ?? clave;
}

/** Texto de un valor del proveedor: «—» vacío, null u objeto vacío; «Sin registros» lista vacía; Sí/No; montos en COP; el resto, tal cual. */
export function textoValorProveedor(v: unknown, clave?: string, padre?: string): string {
  if (clave && esMonto(clave, padre) && (typeof v === "number" || typeof v === "string") && v !== "") {
    const numero = typeof v === "number" ? v : Number(v);
    if (Number.isFinite(numero)) return formatearPesos(numero);
  }
  if (v === null || v === undefined || v === "") return "—";
  if (v === true) return "Sí";
  if (v === false) return "No";
  if (Array.isArray(v)) return v.length === 0 ? "Sin registros" : v.map((item) => textoValorProveedor(item)).join(", ");
  if (typeof v === "object") return Object.keys(v).length === 0 ? "—" : JSON.stringify(v);
  return String(v);
}
