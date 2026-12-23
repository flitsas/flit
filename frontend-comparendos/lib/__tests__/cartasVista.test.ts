import { describe, expect, it } from "vitest";
import {
  argumentosDeRenglones, avisosDeCarta, debeDescartarse, elegirTarjeta, esperaRespuesta, filtrarRenglones, filtrosDeRenglones, hayFiltros, leerFiltroRenglones, limiteVigente, LISTA_POR_DEFECTO, listaAFiltros,
  listaAParams, listaDeParams, opcionesEstadoCarta, plazoDeFila, respuestasDe, situacionRenglon, tarjetaActiva, TARJETAS_CARTAS,
} from "@/lib/cartasVista";
import { detalle, fila, insistencia, renglonCarta } from "./cartas-ejemplo";

const OT = "11111111-2222-3333-4444-555555555555";
const lista = (x: Partial<typeof LISTA_POR_DEFECTO> = {}) => ({ ...LISTA_POR_DEFECTO, ...x });

describe("filtros de la bandeja de cartas en la URL", () => {
  it("recién abierta deja la URL limpia; con filtros, ida y vuelta da lo mismo", () => {
    expect(listaAParams(lista()).toString()).toBe("");
    const e = lista({ empresa: OT, buscar: "ABC123", estado: "PorRadicar", organismo: OT, desde: "2026-12-01", hasta: "2026-12-31", vencidas: true, porConfirmar: true, pagina: 3, tamano: 50 });
    expect(listaDeParams(listaAParams(e))).toEqual(e);
  });

  it("ignora lo que la API rechazaría: estado, identificador, fecha o página que no existen", () => {
    expect(listaDeParams(new URLSearchParams("estado=Inventado&organismo=x&empresa=1&desde=ayer&pagina=-2&tamano=9999&vencidas=quizas"))).toEqual(lista());
    expect(listaDeParams(new URLSearchParams("estado=PorRadicar,Inventado")).estado).toBe("PorRadicar");
    expect(listaDeParams(new URLSearchParams("estado=toString")).estado).toBe("");
  });

  it("a la API van solo los filtros puestos, con cada estado por separado", () => {
    expect(Object.values(listaAFiltros(lista())).every((v) => v === undefined)).toBe(true);
    expect(listaAFiltros(lista({ estado: "EnPreparacion,Enviando" })).estado).toEqual(["EnPreparacion", "Enviando"]);
  });

  it("la empresa del SuperAdmin no cuenta como filtro", () => {
    expect(hayFiltros(lista({ empresa: OT }))).toBe(false);
    expect(hayFiltros(lista({ vencidas: true }))).toBe(true);
  });
});

describe("tarjetas de lo que pide atención", () => {
  it("elegir una la activa, vuelve a la página 1 y conserva la búsqueda; tocarla de nuevo la suelta", () => {
    for (const { id } of TARJETAS_CARTAS) {
      const e = elegirTarjeta(lista({ buscar: "ABC", organismo: OT, pagina: 4 }), id);
      expect(tarjetaActiva(e)).toBe(id);
      expect(e).toMatchObject({ buscar: "ABC", organismo: OT, pagina: 1 });
      expect(tarjetaActiva(elegirTarjeta(e, id))).toBeNull();
    }
  });

  it("cambiar de tarjeta reemplaza la anterior: no se suman filtros que se contradicen", () => {
    const e = elegirTarjeta(elegirTarjeta(lista(), "vencidas"), "porRadicar");
    expect(e).toMatchObject({ estado: "PorRadicar", vencidas: false });
  });

  it("un estado que no está en la lista se nombra con sus partes en vez de decir «Todos»", () => {
    expect(opcionesEstadoCarta("PorRadicar")).toHaveLength(5);
    expect(opcionesEstadoCarta("PorRadicar,EnvioFallido").at(-1)?.texto).toBe("Por radicar o Envío fallido");
  });
});

describe("qué decir de cada carta", () => {
  it("una respuesta sin fondo no cuenta como contestada: el comparendo sigue esperando", () => {
    const r = respuestasDe(fila({ total: 10, respondidos: 5, favorables: 2, desfavorables: 1, sinFondo: 1 }));
    expect(r).toMatchObject({ contestados: 4, esperan: 6 });
    expect(r.detalle).toEqual(["2 favorables", "1 desfavorable", "1 por confirmar", "1 sin respuesta de fondo"]);
  });

  it("el plazo: nada antes de enviarse, la fecha mientras corre, vencido, y nada pendiente", () => {
    expect(plazoDeFila(fila({ estado: "PorRadicar", fechaLimiteRespuesta: null }))).toBeNull();
    expect(plazoDeFila(fila())).toMatchObject({ etiqueta: null, texto: expect.stringMatching(/^Hasta el 23 /) });
    expect(plazoDeFila(fila({ plazoVencido: true }))).toMatchObject({ etiqueta: { texto: "Vencido", tono: "danger" }, texto: expect.stringMatching(/^23 /) });
    expect(plazoDeFila(fila({ total: 1, respondidos: 1, favorables: 1 }))).toEqual({ etiqueta: null, texto: "Nada pendiente" });
  });

  it("después de insistir no muestra la fecha de la carta, que ya no es la que cuenta", () => {
    expect(plazoDeFila(fila({ insistencias: 1 }))).toMatchObject({ etiqueta: { texto: "Con insistencia" }, texto: "Espera respuesta" });
    expect(plazoDeFila(fila({ insistencias: 1, plazoVencido: true }))).toMatchObject({ etiqueta: { texto: "Vencido" }, texto: null });
  });

  it("la fecha que cuenta es la más próxima entre los que esperan, con la insistencia de cada uno", () => {
    const comparendos = [renglonCarta(1), renglonCarta(2), renglonCarta(3, { estado: "Respondido", sentido: "Favorable" })];
    expect(limiteVigente(detalle({}, { comparendos }))).toBe("2026-12-23");
    // El 1 se insistió; el 2 no: manda el plazo viejo del 2.
    expect(limiteVigente(detalle({}, { comparendos, insistencias: [insistencia(1)] }))).toBe("2026-12-23");
    // Los dos insistidos: el 3 ya respondió y no cuenta aunque su plazo sea el más viejo.
    const dos = [insistencia(2, { fechaLimiteRespuesta: "2027-02-01", comparendoIds: ["c1"] }), insistencia(1, { comparendoIds: ["c1", "c2"] })];
    expect(limiteVigente(detalle({}, { comparendos, insistencias: dos }))).toBe("2027-01-05");
    expect(limiteVigente(detalle({}, { comparendos: comparendos.slice(0, 1), insistencias: dos }))).toBe("2027-02-01");
    // Una que no ha salido no corre ningún plazo.
    expect(limiteVigente(detalle({}, { comparendos: comparendos.slice(0, 1), insistencias: [insistencia(1, { estado: "PorRadicar" })] }))).toBe("2026-12-23");
    expect(limiteVigente(detalle({}, { comparendos: comparendos.slice(2) }))).toBeNull();
  });

  it("cada estado dice qué pasa; una enviada y al día no molesta", () => {
    const ids = (d: ReturnType<typeof detalle>) => avisosDeCarta(d).map((a) => a.id);
    expect(ids(detalle())).toEqual([]);
    expect(ids(detalle({ estado: "EnPreparacion" }))).toEqual(["preparando"]);
    expect(ids(detalle({ estado: "Descartada" }))).toEqual(["descartada"]);
    expect(ids(detalle({ porConfirmar: true, plazoVencido: true, puedeInsistir: true }))).toEqual(["porRegistrar", "vencida"]);
    expect(avisosDeCarta(detalle({ estado: "EnvioFallido" }, { motivoFallo: "El buzón está lleno." }))[0]).toMatchObject({ titulo: "La carta no salió", texto: "El buzón está lleno." });
    // Por portal FLIT no envía nada: lo que falló fue el PDF.
    expect(avisosDeCarta(detalle({ estado: "EnvioFallido", canal: "Portal" }))[0].titulo).toBe("No se pudo armar el PDF");
    expect(avisosDeCarta(detalle({ estado: "PorRadicar", canal: "Portal" }, { instrucciones: "Entra al portal." }))[0].texto).toBe("Entra al portal.");
  });

  it("cuando reintentar fallaría igual lo dice el motivo, que llega sin punto final", () => {
    const d = detalle({ estado: "EnvioFallido" }, { motivoFallo: "El texto aprobado se retiró. Descarta esta carta y ármala de nuevo" });
    expect(debeDescartarse(d)).toBe(true);
    expect(avisosDeCarta(d)[0].texto).toBe("El texto aprobado se retiró. Descarta esta carta y ármala de nuevo.");
    expect(debeDescartarse(detalle({ estado: "EnvioFallido" }, { motivoFallo: "El buzón está lleno" }))).toBe(false);
    expect(debeDescartarse(detalle({ estado: "EnvioFallido" }))).toBe(false);
  });

  it("vencida: cuántos siguen sin respuesta de fondo, y si ya hay una insistencia en camino", () => {
    const base = { plazoVencido: true, respondidos: 2, favorables: 1, sinFondo: 1 };
    expect(avisosDeCarta(detalle({ ...base, puedeInsistir: true }))[0].texto).toBe("Siguen 2 comparendos sin respuesta de fondo.");
    expect(avisosDeCarta(detalle({ ...base, puedeInsistir: false }))[0].texto).toContain("Ya hay una insistencia en camino.");
  });
});

describe("los comparendos de la carta", () => {
  const varios = [
    renglonCarta(1),
    renglonCarta(2, { sentido: "SinFondo", argumentos: ["C", "F"] }),
    renglonCarta(3, { estado: "Respondido", sentido: "Favorable", argumentos: ["F", "A"] }),
  ];

  it("esperan los enviados sin respuesta y los que contestaron sin resolver", () => {
    expect(varios.map(esperaRespuesta)).toEqual([true, true, false]);
    expect(esperaRespuesta(renglonCarta(4, { estado: "PorRadicar" }))).toBe(false);
    expect(varios.map((r) => situacionRenglon(r).texto)).toEqual(["Espera respuesta", "Sin respuesta de fondo", "Favorable"]);
    expect(situacionRenglon(renglonCarta(4, { estado: "PorRadicar" })).texto).toBe("Por radicar");
  });

  it("ofrece solo los filtros que separan algo", () => {
    expect(filtrosDeRenglones(varios).map((f) => f.etiqueta)).toEqual(["Todos (3)", "Esperan respuesta (2)", "Favorables (1)", "Sin respuesta de fondo (1)"]);
    expect(filtrosDeRenglones([renglonCarta(1), renglonCarta(2)])).toEqual([]);
    expect(leerFiltroRenglones("Inventado")).toBe("");
  });

  it("busca por número o placa, sin importar mayúsculas, junto con el filtro", () => {
    expect(filtrarRenglones(varios, "Espera", "").map((r) => r.orden)).toEqual([1, 2]);
    expect(filtrarRenglones(varios, "Espera", " abc002 ").map((r) => r.orden)).toEqual([2]);
    expect(filtrarRenglones(varios, "", "0000000003").map((r) => r.orden)).toEqual([3]);
  });

  it("los argumentos salen de la A a la J con su nombre y cuántos comparendos cubren", () => {
    expect(argumentosDeRenglones(varios)).toEqual([
      { letra: "A", nombre: "Prescripción", total: 1 },
      { letra: "C", nombre: "Caducidad", total: 2 },
      { letra: "F", nombre: "Notificación", total: 2 },
    ]);
  });
});
