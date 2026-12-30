// Catálogo de presentación de los productos de la suite: lo que dice el landing, las tarjetas del inicio y la pantalla
// «Próximamente». Primera versión del texto (2026-10-02); el área de diseño y la comercial lo ajustarán. Función pura.
//
// Qué productos ve cada usuario y si ya están desplegados lo decide la API (`GET /me/apps`, `comingSoon`); esto solo
// los describe. Los nombres de ícono son los de platform.products (los traduce `appIcon` de @flit/shell).

export interface ProductInfo {
  code: string;
  name: string;
  icon: string;
  /** Una línea para tarjetas. */
  tagline: string;
  /** Un párrafo para la sección del producto. */
  description: string;
  features: string[];
  /** Para quién es. */
  audiences: string[];
  /**
   * Cómo lo presenta el landing (público, sin sesión). En el inicio con sesión manda la API: `comingSoon` de
   * `GET /me/apps`, que sale de `Suite:Hosts:ComingSoon` por ambiente. Es un valor a mano: al liberar un producto en
   * producción hay que cambiarlo aquí.
   */
  status: "available" | "soon";
  /**
   * Producto interno de FLIT: no se ofrece en el landing. Su ficha se conserva porque el inicio con sesión la usa para
   * describir la tarjeta a quien sí lo tiene (`GET /me/apps` decide quién).
   */
  internal?: boolean;
}

export const PRODUCTS: ProductInfo[] = [
  {
    code: "tramites",
    name: "Trámites",
    icon: "file-text",
    tagline: "Matrículas, traspasos y demás trámites vehiculares, de la radicación a la entrega.",
    description:
      "Gestiona cada trámite vehicular ante los organismos de tránsito en un solo flujo: validación de identidad, " +
      "documentos, firmas, radicación y seguimiento, con la información del RUNT a la mano y sin papeles sueltos.",
    features: [
      "Matrícula inicial, traspaso y otros trámites con su proceso completo",
      "Consulta y confirmación automática en el RUNT",
      "Validación biométrica de identidad y firma de mandatos y contratos",
      "Lectura inteligente de documentos y cargue masivo",
      "Bandeja para organismos de tránsito con radicado y trazabilidad",
      "Reportes y consultas de la operación",
    ],
    audiences: ["Concesionarios", "Renting y leasing", "Gestores de trámites", "Organismos de tránsito"],
    status: "available",
  },
  {
    code: "comparendos",
    name: "Comparendos",
    icon: "ticket",
    tagline: "Encuentra, gestiona y defiende los comparendos de tu flota a tiempo.",
    description:
      "Detecta los comparendos de tus vehículos apenas aparecen, controla cada plazo y gestiona su defensa con apoyo " +
      "jurídico, para pagar solo lo que corresponde y en el mejor momento.",
    features: [
      "Monitoreo de comparendos por NIT y por placa",
      "Alertas de plazos para descuentos, descargos y prescripción",
      "Lectura automática de notificaciones",
      "Derechos de petición con apoyo jurídico",
      "Seguimiento de cada caso hasta su cierre",
      "Reportes por vehículo, conductor y cliente",
    ],
    audiences: ["Renting y leasing", "Administradores de flotas", "Empresas de transporte"],
    status: "available",
  },
  {
    code: "iruc",
    name: "IRUC",
    icon: "file-text",
    tagline: "Consulta la información que tu operación necesita, con tu cupo a la mano.",
    description:
      "Consulta los servicios de información habilitados para tu compañía desde el portal o por API, con un cupo por " +
      "servicio que FLIT asigna y tú consultas en tiempo real: ves cuánto te queda, recibes avisos al 80 % y al 100 %, y queda registrado cada consulta.",
    features: [
      "Consultas de los servicios habilitados para tu compañía",
      "Cupo por servicio con su precio y su vigencia",
      "Avisos al 80 % y al 100 % del cupo",
      "Historial de consultas con filtros",
      "Integración por API para tus sistemas",
      "Reportes de consumo y gasto",
    ],
    audiences: ["Empresas con operación de consulta", "Equipos de análisis y validación", "Áreas de riesgo y cumplimiento"],
    status: "available",
    internal: true,
  },
  {
    code: "diagnostico",
    name: "Diagnóstico",
    icon: "gauge",
    tagline: "El estado legal y documental de cada vehículo en una sola consulta.",
    description:
      "Consolida en un informe lo que hoy se consulta en varias fuentes: estado en el RUNT, multas, SOAT, revisión " +
      "técnico-mecánica e historial, para un vehículo o para toda tu flota.",
    features: [
      "Consulta consolidada de RUNT, SIMIT, SOAT y revisión técnico-mecánica",
      "Historial del vehículo: propietarios, limitaciones y prendas",
      "Alertas de vencimiento de documentos",
      "Diagnóstico de flota completa por lotes",
      "Informes descargables para compra, retoma o aseguramiento",
    ],
    audiences: ["Concesionarios y compraventas", "Aseguradoras", "Renting y leasing", "Flotas"],
    status: "available",
  },
  {
    // HU #14695 · M19 (spec-visual §3.11). `receipt` es el ícono de platform.products; @flit/shell lo dibuja con `pesos`.
    code: "impuestos",
    name: "Impuestos",
    icon: "receipt",
    tagline: "Liquidación del impuesto vehicular de tus placas",
    description:
      "Liquida el impuesto vehicular de una placa o de toda tu flota con los datos del RUNT, y guarda los recibos en PDF " +
      "para pagar en el departamento que corresponda.",
    features: [
      "Liquidación por placa con datos del RUNT",
      "Liquidación masiva por lotes con avance en línea",
      "Recibos en PDF descargables",
      "Tablero con totales por compañía y rango de fechas",
      "Reportes filtrables y exportables",
    ],
    audiences: ["Flotas", "Concesionarios", "Gestores de trámites"],
    status: "available",
  },
  {
    // ADR-0102. `truck` es el ícono de platform.products; @flit/shell lo dibuja con el glifo de placa del kit.
    code: "flotas",
    name: "Flotas",
    icon: "truck",
    tagline: "Vehículos, vencimientos y activos de tu flota",
    description:
      "Administra los vehículos de tu empresa en un solo lugar: vencimientos de SOAT y revisión técnico-mecánica, " +
      "hoja de vida, siniestros y mantenimientos, apoyado en la información de Trámites, Comparendos, Impuestos y Diagnóstico.",
    features: [
      "Alta de flota por archivo o por placas, con datos del RUNT",
      "Vencimientos de SOAT y revisión técnico-mecánica con alertas",
      "Ficha del vehículo con comparendos, impuestos y trámites",
      "Siniestros, mantenimientos y odómetro",
      "Conciliación del inventario de activos",
      "Contratos, conductores y plan estratégico de seguridad vial",
    ],
    audiences: ["Renting y leasing", "Administradores de flotas", "Empresas de transporte"],
    status: "soon",
  },
];

/** Los productos que se ofrecen en el landing, sin sesión: todo el catálogo menos los internos. */
export const PUBLIC_PRODUCTS: ProductInfo[] = PRODUCTS.filter((p) => !p.internal);

export function productInfo(code: string): ProductInfo | null {
  return PRODUCTS.find((p) => p.code === code) ?? null;
}
