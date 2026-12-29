// Textos inventados para las pruebas del editor (DP 2.0, S4.6): pocos bloques, con lo que cambia de uno a otro.
import type { ArgumentoTexto, BloqueTexto, EstadoTextos, Letra, VersionTexto, VersionTextoResumen } from "@/lib/textosDp";

export const resumenTexto = (extra: Partial<VersionTextoResumen> = {}): VersionTextoResumen => ({
  id: "f1", numero: 1, estado: "Aprobada", esDeFlit: true, nota: "Primera versión.", creadaEn: "2026-12-01T10:00:00Z", aprobadaEn: "2026-12-01T15:00:00Z", aprobadaPor: "legal@flit.test", retiradaEn: null, revision: "r1", ...extra,
});

export const argumentoTexto = (letra: Letra, corto: string, extra: Partial<ArgumentoTexto> = {}): ArgumentoTexto => ({
  letra, activo: true, corto, titulo: `Título de ${letra}`, norma: `Norma de ${letra}`, condicion: `Cuándo aplica ${letra}.`, fundamento: [`Primer párrafo de ${letra}.`, `Segundo párrafo de ${letra}.`], peticion: `Pido lo de ${letra}.`, pruebas: [`Prueba de ${letra}`], igualAFlit: true, ...extra,
});

export const bloqueTexto = (clave: string, grupo: string, nombre: string, texto: string, extra: Partial<BloqueTexto> = {}): BloqueTexto => ({
  clave, grupo, nombre, ayuda: null, texto, textoFlit: texto, variables: ["empresa.nombre", "carta.varios"], opcional: false, porRenglon: false, ...extra,
});

export const versionTexto = (extra: Partial<VersionTextoResumen> = {}): VersionTexto => ({
  version: resumenTexto(extra),
  argumentos: [argumentoTexto("A", "Prescripción"), argumentoTexto("C", "Caducidad")],
  bloques: [
    bloqueTexto("carta.hechos", "Carta", "Hechos", "{{empresa.nombre}} es la propietaria.", { ayuda: "Un hecho por renglón.", porRenglon: true }),
    bloqueTexto("insistencia.hechos", "Insistencia", "Hechos", "Ya pasó el plazo."),
    bloqueTexto("insistencia.advertencia", "Insistencia", "Advertencia final", "Si no responden, seguirá una tutela.", { opcional: true }),
    bloqueTexto("correo.cuerpo", "Correo al organismo", "Texto con la carta", "Adjuntamos la carta."),
  ],
  variablesArgumento: ["empresa.nombre", "organismo.nombre"],
});

export const estadoTextos = (extra: Partial<EstadoTextos> = {}): EstadoTextos => ({
  vigente: resumenTexto(), borrador: null, flit: resumenTexto(), flitMejoro: false, historial: [], puedeAprobar: true, ...extra,
});
