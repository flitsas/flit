// Cartas de mentira para las pruebas de DP 2.0: nombres, documentos y correos inventados.
import type { CartaDetalle, CartaFila, CartaPreparada, Insistencia, RenglonCarta, RenglonPreparado } from "@/lib/cartasDp";

export const renglon = (n: number, extra: Partial<RenglonPreparado> = {}): RenglonPreparado => ({
  comparendoId: `c${n}`,
  orden: n,
  numero: `0500100000000000000${n}`,
  placa: `ABC${String(n).padStart(3, "0")}`,
  fecha: "2024-03-05",
  codigo: "C29",
  valor: 500000,
  argumentos: [{ letra: "F", nombre: "Caducidad", razon: "Pasó más de un año desde el 2024-03-05." }],
  ...extra,
});

export function carta(clave: string, extra: Partial<CartaPreparada> = {}): CartaPreparada {
  const comparendos = extra.comparendos ?? [renglon(1), renglon(2)];
  return {
    clave,
    propietarioDocumento: "900000001",
    propietarioNombre: "Transportes de Prueba S.A.S.",
    organismoId: `ot-${clave}`,
    organismo: `Movilidad ${clave}`,
    parte: 1,
    partes: 1,
    canal: "Correo",
    canalComprobado: true,
    enlacePortal: null,
    instrucciones: null,
    correosDestino: [`peticiones-${clave}@ejemplo.test`],
    correosCopia: [],
    representante: "Rosa Representante",
    anexos: [],
    total: comparendos.length,
    valorTotal: comparendos.reduce((s, c) => s + (c.valor ?? 0), 0),
    bloqueos: [],
    advertencias: [],
    ...extra,
    comparendos,
  };
}

export const fila = (extra: Partial<CartaFila> = {}): CartaFila => ({
  id: "k1", tenantId: "e1", empresa: "Empresa de Prueba", radicado: "DP-20261223-0001", propietarioDocumento: "900000001", propietarioNombre: "Transportes de Prueba S.A.S.",
  organismoId: "ot-1", organismo: "Movilidad de Prueba", canal: "Correo", estado: "Enviada", total: 3, valorTotal: 1500000, sinValor: 0, creadaEn: "2026-12-01T15:00:00Z", fechaRadicacion: "2026-12-01",
  fechaLimiteRespuesta: "2026-12-23", limiteVigente: "2026-12-23", plazoVencido: false, respondidos: 0, favorables: 0, desfavorables: 0, sinFondo: 0, insistencias: 0, puedeInsistir: false, envioAutomatico: false, porConfirmar: false, correoPorLeer: false,
  ...extra,
});

export const renglonCarta = (n: number, extra: Partial<RenglonCarta> = {}): RenglonCarta => ({
  derechoPeticionId: `d${n}`, comparendoId: `c${n}`, orden: n, numero: `0500100000${String(n).padStart(10, "0")}`, placa: `ABC${String(n).padStart(3, "0")}`, fecha: "2024-03-05", codigo: "C29", valor: 500000,
  argumentos: ["C"], estado: "Enviado", sentido: null, fechaRespuesta: null, radicadoRespuesta: null, soporteRespuestaId: null, respuestaAutomatica: false, sinPlazo: null,
  ...extra,
});

export const insistencia = (numero: number, extra: Partial<Insistencia> = {}): Insistencia => ({
  id: `i${numero}`, numero, radicado: `IDP-20261211-000${numero}`, canal: "Correo", estado: "Enviada", total: 1, creadaEn: "2026-12-11T10:00:00Z", fechaRadicacion: "2026-12-11", fechaLimiteRespuesta: "2027-01-05",
  radicadoOrganismo: null, documentoId: null, soporteRadicacionId: null, motivoFallo: null, reintentable: extra.estado === "EnvioFallido", puedeAnularRadicacion: false, sigueCierta: true, envioAutomatico: false, comparendoIds: ["c1"],
  ...extra,
});

export function detalle(carta: Partial<CartaFila> = {}, extra: Partial<CartaDetalle> = {}): CartaDetalle {
  const comparendos = extra.comparendos ?? [renglonCarta(1), renglonCarta(2), renglonCarta(3)];
  return {
    carta: fila({ total: comparendos.length, ...carta }), enlacePortal: null, instrucciones: null, correosDestino: ["peticiones@ejemplo.test"], correosCopia: [], representante: "Rosa Representante", textoVersion: "FLIT · versión 1",
    tipologia: null, radicadoOrganismo: null, documentoId: "doc1", soporteRadicacionId: null, motivoFallo: null, reintentable: carta.estado === "EnvioFallido", puedeAnularRadicacion: false, argumentos: [{ letra: "C", nombre: "Caducidad" }], anexos: [], insistencias: [], correos: [],
    ...extra, comparendos,
  };
}
