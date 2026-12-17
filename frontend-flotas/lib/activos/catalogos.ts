/** Catálogos del control del activo (Kyverum shared/activos.ts); espejo de Entidades.cs y RiesgoActivo.cs en core-flotas. */
export const ESTADOS_ACTIVO = ["activo", "por_aclarar", "vendido", "traspasado", "baja"] as const;
export type EstadoActivo = (typeof ESTADOS_ACTIVO)[number];
export const ESTADO_ACTIVO_TEXTO: Record<EstadoActivo, string> = {
  activo: "En la flota", por_aclarar: "Por aclarar", vendido: "Vendido", traspasado: "Traspasado a otra sociedad", baja: "Dado de baja",
};

export const TIPOS_SINIESTRO = ["solo_danos", "heridos_leves", "heridos_graves", "fatalidad", "hurto", "otro"] as const;
export type TipoSiniestro = (typeof TIPOS_SINIESTRO)[number];
export const TIPO_SINIESTRO_TEXTO: Record<TipoSiniestro, string> = {
  solo_danos: "Solo daños", heridos_leves: "Con heridos leves", heridos_graves: "Con heridos graves", fatalidad: "Con víctimas fatales", hurto: "Hurto", otro: "Otro",
};
export const RECLAMOS = ["sin_reclamo", "en_tramite", "pagado", "negado"] as const;
export type Reclamo = (typeof RECLAMOS)[number];
export const RECLAMO_TEXTO: Record<Reclamo, string> = { sin_reclamo: "Sin reclamación", en_tramite: "Reclamación en trámite", pagado: "Indemnización pagada", negado: "Reclamación negada" };
export const ORIGENES_SINIESTRO = ["locatario", "aseguradora", "empresa"] as const;
export type OrigenSiniestro = (typeof ORIGENES_SINIESTRO)[number];
export const ORIGEN_SINIESTRO_TEXTO: Record<OrigenSiniestro, string> = {
  locatario: "Lo reportó el locatario", aseguradora: "Lo reportó la aseguradora", empresa: "Lo registró la empresa",
};
export const TIPOS_MANTENIMIENTO = ["preventivo", "correctivo"] as const;
export type TipoMantenimiento = (typeof TIPOS_MANTENIMIENTO)[number];

export type Nivel = "alto" | "medio" | "bajo";
export const NIVEL_TEXTO: Record<Nivel, string> = { alto: "Riesgo alto", medio: "Riesgo medio", bajo: "Sin alertas" };
