import { describe, expect, it } from "vitest";
import {
  avisosDeCarta, contarArgumentos, debeDescartarse, elegirTarjeta, esperaRespuesta, filtrarRenglones, filtrosDeRenglones, hayFiltros, leerFiltroRenglones, LISTA_POR_DEFECTO, listaAFiltros,
  listaAParams, listaDeParams, opcionesEstadoCarta, pieDeVencidas, plazoDeFila, respuestasDe, seInsiste, sinPlazo, situacionRenglon, tarjetaActiva, TARJETAS_CARTAS,
} from "@/lib/cartasVista";
import type { CartaFila, Insistencia, RenglonCarta } from "@/lib/cartasDp";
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
    expect(plazoDeFila(fila({ total: 1, respondidos: 1, favorables: 1, limiteVigente: null }))).toEqual({ etiqueta: null, texto: "Nada pendiente" });
    // Los que esperan ya no tienen plazo que vigilar, pero no se dice que nadie espera. La lista no trae por qué.
    const sinVigilar = { total: 5, respondidos: 3, favorables: 2, sinFondo: 1, limiteVigente: null };
    expect(plazoDeFila(fila(sinVigilar))).toEqual({ etiqueta: null, texto: "Los que faltan no tienen plazo que vigilar" });
    expect(plazoDeFila(fila({ ...sinVigilar, total: 3, insistencias: 1 }))).toEqual({ etiqueta: { texto: "Con insistencia", tono: "info" }, texto: "El que falta no tiene plazo que vigilar" });
  });

  it("en la ficha sí se sabe por qué los que faltan no tienen plazo", () => {
    const motivo = (...sinPlazos: RenglonCarta["sinPlazo"][]) => sinPlazo(fila({ total: sinPlazos.length + 1, respondidos: 1, favorables: 1, limiteVigente: null }), [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), ...sinPlazos.map((x, n) => renglonCarta(n + 2, { sinPlazo: x }))]);
    expect(motivo("Pagado")).toBe("El que falta ya se pagó");
    expect(motivo("Inactivado")).toBe("El que falta se inactivó a mano");
    expect(motivo("DejoDeAparecer")).toBe("El que falta dejó de aparecer");
    expect(motivo("Pagado", "Pagado")).toBe("Los que faltan ya se pagaron");
    expect(motivo("Pagado", "DejoDeAparecer")).toBe("Los que faltan dejaron de aparecer o ya se pagaron");
    expect(motivo("Pagado", "Inactivado", "DejoDeAparecer")).toBe("Los que faltan dejaron de aparecer, se inactivaron a mano o ya se pagaron");
    // Uno sin fecha límite y sin motivo: no se inventa que se pagó.
    expect(motivo(null)).toBe("El que falta no tiene plazo que vigilar");
    expect(motivo("Pagado", null)).toBe("Los que faltan no tienen plazo que vigilar");
    expect(motivo()).toBe("Nada pendiente");
  });

  it("después de insistir, la fecha es la que cuenta hoy y no la de la carta", () => {
    const insistida = { insistencias: 1, fechaLimiteRespuesta: "2026-12-23", limiteVigente: "2027-01-15" };
    expect(plazoDeFila(fila(insistida))).toMatchObject({ etiqueta: { texto: "Con insistencia" }, texto: expect.stringMatching(/^Hasta el 15 /) });
    expect(plazoDeFila(fila({ ...insistida, plazoVencido: true }))).toMatchObject({ etiqueta: { texto: "Vencido" }, texto: expect.stringMatching(/^15 /) });
    expect(avisosDeCarta(detalle({ ...insistida, plazoVencido: true }))[0].titulo).toMatch(/venció el 15 /);
  });

  it("cada estado dice qué pasa; una enviada y al día no molesta", () => {
    const ids = (d: ReturnType<typeof detalle>) => avisosDeCarta(d).map((a) => a.id);
    expect(ids(detalle())).toEqual([]);
    expect(ids(detalle({ estado: "EnPreparacion" }))).toEqual(["preparando"]);
    expect(ids(detalle({ estado: "Descartada" }))).toEqual(["descartada"]);
    expect(ids(detalle({ porConfirmar: true, plazoVencido: true, puedeInsistir: true }))).toEqual(["porRegistrar", "vencida"]);
    // El que no se reconoció avisa, y se puede insistir; con una respuesta por registrar sobra.
    expect(ids(detalle({ correoPorLeer: true, plazoVencido: true, puedeInsistir: true }))).toEqual(["porLeer", "vencida"]);
    expect(seInsiste(fila({ correoPorLeer: true, puedeInsistir: true }))).toBe(true);
    expect(ids(detalle({ correoPorLeer: true, porConfirmar: true }))).toEqual(["porRegistrar"]);
    expect(avisosDeCarta(detalle({ estado: "EnvioFallido" }, { motivoFallo: "El buzón está lleno." }))[0]).toMatchObject({ titulo: "La carta no salió", texto: "El buzón está lleno." });
    // Por portal FLIT no envía nada: lo que falló fue el PDF.
    expect(avisosDeCarta(detalle({ estado: "EnvioFallido", canal: "Portal" }))[0].titulo).toBe("No se pudo armar el PDF");
    expect(avisosDeCarta(detalle({ estado: "PorRadicar", canal: "Portal" }, { instrucciones: "Entra al portal." }))[0].texto).toBe("Entra al portal.");
  });

  it("cuando reintentar fallaría igual lo dice la API, no el texto del motivo", () => {
    const motivoFallo = "El texto aprobado se retiró. Descarta esta carta y ármala de nuevo";
    expect(debeDescartarse(detalle({ estado: "EnvioFallido" }, { motivoFallo: "Se retiró el texto", reintentable: false }))).toBe(true);
    expect(debeDescartarse(detalle({ estado: "EnvioFallido" }, { motivoFallo, reintentable: true }))).toBe(false);
    // Una que salió bien tampoco se reintenta, y no por eso se descarta.
    expect(debeDescartarse(detalle({}, { reintentable: false }))).toBe(false);
    // El motivo llega sin punto final.
    expect(avisosDeCarta(detalle({ estado: "EnvioFallido" }, { motivoFallo }))[0].texto).toBe(`${motivoFallo}.`);
  });

  it("vencida: cuántos siguen sin respuesta de fondo; con una respuesta sin registrar, eso va primero", () => {
    const base = { plazoVencido: true, respondidos: 2, favorables: 1, sinFondo: 1, puedeInsistir: true };
    const comparendos = (extra: Partial<RenglonCarta> = {}) => ({ comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), renglonCarta(2, { sentido: "SinFondo" }), renglonCarta(3, extra)] });
    expect(avisosDeCarta(detalle(base, comparendos()))[0].texto).toBe("Siguen 2 comparendos sin respuesta de fondo.");
    // Por el pagado no se insiste: no se cuenta.
    expect(avisosDeCarta(detalle(base, comparendos({ sinPlazo: "Pagado" })))[0].texto).toBe("Sigue 1 comparendo sin respuesta de fondo.");
    const llego = avisosDeCarta(detalle({ ...base, porConfirmar: true }, comparendos()));
    expect(llego.map((a) => a.id)).toEqual(["porRegistrar", "vencida"]);
    expect(llego[1].texto).toMatch(/Registra primero la respuesta que llegó/);
    expect(seInsiste(fila({ puedeInsistir: true }))).toBe(true);
    expect(seInsiste(fila({ puedeInsistir: true, porConfirmar: true }))).toBe(false);
    expect(seInsiste(fila({ puedeInsistir: false }))).toBe(false);
  });

  it("la insistencia que no ha llegado reemplaza al aviso de plazo vencido; la que ya salió, no", () => {
    const con = (...estados: string[]) => detalle({ plazoVencido: true }, { insistencias: estados.map((estado, i) => insistencia(i + 1, { estado, motivoFallo: "El buzón está lleno" })) });
    const ids = (d: ReturnType<typeof detalle>) => avisosDeCarta(d).map((a) => a.id);
    expect(ids(con("Enviando"))).toEqual(["insistenciaEnCurso"]);
    expect(ids(con("PorRadicar"))).toEqual(["insistenciaPorRadicar"]);
    expect(ids(con("Enviada", "Descartada"))).toEqual(["vencida"]);
    // La que cuenta es la que falta, aunque haya otras antes.
    expect(ids(con("Enviada", "EnvioFallido"))).toEqual(["insistenciaFallida"]);
    expect(avisosDeCarta(con("EnvioFallido"))[0].texto).toBe("El buzón está lleno.");
  });

  it("una insistencia por radicar que ya contestaron pide descartarla, y dice por cuántos", () => {
    const si = { estado: "Respondido", sentido: "Desfavorable" };
    const con = (estado: string, ids: string[], contestados: number[]) =>
      avisosDeCarta(detalle({ plazoVencido: true }, { comparendos: [1, 2, 3].map((n) => renglonCarta(n, contestados.includes(n) ? si : {})), insistencias: [insistencia(1, { estado, comparendoIds: ids, sigueCierta: !ids.some((x) => contestados.includes(Number(x.slice(1)))) })] }))[0];
    expect(con("PorRadicar", ["c1", "c2", "c3"], [])).toMatchObject({ id: "insistenciaPorRadicar" });
    expect(con("PorRadicar", ["c1", "c2", "c3"], [2])).toMatchObject({ id: "insistenciaContestada", titulo: "El organismo ya respondió por 1 de los 3 comparendos de la insistencia", texto: expect.stringMatching(/descártala y arma otra, para no reclamar por el que ya tiene respuesta/) });
    expect(con("PorRadicar", ["c1", "c2", "c3"], [1, 2])).toMatchObject({ texto: expect.stringMatching(/por los que ya tienen respuesta/) });
    expect(con("PorRadicar", ["c1", "c2"], [1, 2])).toMatchObject({ titulo: "El organismo ya respondió por todos los comparendos de la insistencia", texto: "No la radiques: descártala." });
    expect(con("PorRadicar", ["c1"], [1])).toMatchObject({ titulo: "El organismo ya respondió" });
    // El que contestaron no iba en la insistencia.
    expect(con("PorRadicar", ["c1", "c2"], [3])).toMatchObject({ id: "insistenciaPorRadicar" });
    // La que falló se arma de nuevo al reintentarla.
    expect(con("EnvioFallido", ["c1", "c2"], [1])).toMatchObject({ id: "insistenciaFallida" });
  });

  it("el motivo de un rebote empieza con mayúscula: la API lo manda como mitad de una frase", () => {
    const motivoFallo = "el correo no le llegó al organismo (pqrs@ejemplo.test): el buzón está lleno. Revisa su correo de radicación";
    const texto = `E${motivoFallo.slice(1)}.`;
    expect(avisosDeCarta(detalle({ estado: "EnvioFallido" }, { motivoFallo }))[0].texto).toBe(texto);
    expect(avisosDeCarta(detalle({}, { insistencias: [insistencia(1, { estado: "EnvioFallido", motivoFallo })] }))[0].texto).toBe(texto);
  });

  it("una insistencia que falló y ya no tiene por quién insistir dice que solo falta descartarla", () => {
    const con = (comparendoIds: string[], renglones: Partial<RenglonCarta>[], extra: Partial<Insistencia> = {}, carta: Partial<CartaFila> = {}) =>
      avisosDeCarta(detalle({ plazoVencido: true, ...carta }, { comparendos: renglones.map((r, n) => renglonCarta(n + 1, r)), insistencias: [insistencia(1, { estado: "EnvioFallido", motivoFallo: "El correo rebotó", reintentable: false, comparendoIds, ...extra })] }))[0];
    const [si, sinFondo] = [{ estado: "Respondido", sentido: "Favorable" }, { sentido: "SinFondo" }];
    const yaNo = { id: "insistenciaFallida", tono: "warning", titulo: "Esta insistencia ya no hace falta", texto: "Ya no hay que insistir por ninguno de sus comparendos. Solo falta descartarla." };
    const noSalio = { id: "insistenciaFallida", tono: "error", titulo: "La insistencia no salió", texto: "El correo rebotó." };
    expect(con(["c1", "c2"], [si, si])).toEqual(yaNo);
    // El que espera no iba en la insistencia.
    expect(con(["c1"], [si, {}])).toEqual(yaNo);
    // Por el otro ya no se insiste, aunque la carta tenga uno con plazo que no iba en la insistencia.
    for (const sinPlazo of ["Pagado", "Inactivado", "DejoDeAparecer"] as const) expect(con(["c1", "c2"], [si, { sinPlazo }, {}])).toEqual(yaNo);
    // Que en la carta no corra ningún plazo no basta: puede faltar la fecha.
    expect(con(["c1", "c2"], [si, {}], {}, { limiteVigente: null })).toEqual(noSalio);
    // Queda alguno: lo que pasa es que volvería a fallar, y manda el motivo.
    expect(con(["c1", "c2"], [si, {}])).toEqual(noSalio);
    expect(con(["c1", "c2"], [si, sinFondo])).toEqual(noSalio);
    // Si reintentar sirve, no se manda a descartar.
    expect(con(["c1"], [si], { reintentable: true })).toEqual(noSalio);
  });

  it("una insistencia por radicar que ya no tiene por quién insistir pide descartarla", () => {
    const con = (sigueCierta: boolean, ...renglones: Partial<RenglonCarta>[]) =>
      avisosDeCarta(detalle({ plazoVencido: true }, { comparendos: [...renglones, {}].map((r, n) => renglonCarta(n + 1, r)), insistencias: [insistencia(1, { estado: "PorRadicar", canal: "Portal", comparendoIds: renglones.map((_, n) => `c${n + 1}`), sigueCierta })] }))[0];
    const yaNo = { id: "insistenciaContestada", tono: "warning", titulo: "Esta insistencia ya no hace falta", texto: "Ya no hay que insistir por ninguno de sus comparendos. No la radiques: descártala." };
    const si = { estado: "Respondido", sentido: "Desfavorable" };
    expect(con(true, { sinPlazo: "Pagado" })).toEqual(yaNo);
    expect(con(true, { sinPlazo: "Inactivado" }, { sinPlazo: "Pagado" })).toEqual(yaNo);
    // Contestaron por uno y el otro se pagó: no hay otra que armar.
    expect(con(false, si, { sinPlazo: "Pagado" })).toEqual(yaNo);
    expect(con(true, { sinPlazo: "Pagado" }, {})).toMatchObject({ id: "insistenciaPorRadicar" });
    expect(con(false, si, si)).toMatchObject({ titulo: "El organismo ya respondió por todos los comparendos de la insistencia" });
  });

  it("la insistencia que dejó de ser cierta no se radica, aunque todos sus comparendos sigan esperando", () => {
    const con = (sigueCierta: boolean, ...renglones: Partial<RenglonCarta>[]) =>
      avisosDeCarta(detalle({}, { comparendos: renglones.map((r, n) => renglonCarta(n + 1, r)), insistencias: [insistencia(1, { estado: "PorRadicar", comparendoIds: renglones.map((_, n) => `c${n + 1}`), sigueCierta })] }))[0];
    // Contestaron sin fondo antes de armarla: el escrito ya lo dice.
    expect(con(true, { sentido: "SinFondo" }, {})).toMatchObject({ id: "insistenciaPorRadicar" });
    // Contestaron sin fondo después de armarla, avisaron que está en estudio o se anuló la respuesta: la API no dice cuál, y el texto vale para las tres.
    const cambio = { id: "insistenciaContestada", titulo: "El escrito de la insistencia ya no es exacto", texto: expect.stringMatching(/contestó sin resolver, avisó que está en estudio o amplió el plazo, o se anuló una respuesta.*No la radiques.*descártala y arma otra si hace falta\.$/) };
    expect(con(false, { sentido: "SinFondo" }, {})).toMatchObject(cambio);
    expect(con(false, {}, {})).toMatchObject(cambio);
    // El que ya tiene respuesta no iba en la insistencia: no se cuenta.
    expect(avisosDeCarta(detalle({}, { comparendos: [renglonCarta(1, { sentido: "SinFondo" }), renglonCarta(2, { estado: "Respondido", sentido: "Favorable" })], insistencias: [insistencia(1, { estado: "PorRadicar", comparendoIds: ["c1"], sigueCierta: false })] }))[0])
      .toMatchObject({ titulo: "El escrito de la insistencia ya no es exacto" });
    // Dejó de aparecer en la fuente: no se dice que el organismo respondió.
    const desaparecio = { estado: "Respondido", sentido: "FavorablePorConfirmar", respuestaAutomatica: true };
    expect(con(false, desaparecio, {})).toMatchObject({ titulo: "1 de los 2 comparendos de la insistencia ya no espera respuesta", texto: "No la radiques: descártala y arma otra sin ese comparendo." });
    expect(con(false, desaparecio, desaparecio, {})).toMatchObject({ titulo: "2 de los 3 comparendos de la insistencia ya no esperan respuesta", texto: "No la radiques: descártala y arma otra sin esos comparendos." });
    expect(con(false, desaparecio, desaparecio)).toMatchObject({ titulo: "Los comparendos de la insistencia ya no esperan respuesta", texto: "No la radiques: descártala." });
    expect(con(false, desaparecio)).toMatchObject({ titulo: "El comparendo de la insistencia ya no espera respuesta" });
  });

  it("en la lista y en Inicio se distingue en cuáles falta insistir", () => {
    expect(plazoDeFila(fila({ plazoVencido: true, puedeInsistir: true }))?.texto).not.toMatch(/insistencia/);
    expect(plazoDeFila(fila({ plazoVencido: true, puedeInsistir: false }))?.texto).toMatch(/· insistencia sin terminar$/);
    expect(pieDeVencidas(null)).toBe("Sin respuesta en el plazo");
    expect(pieDeVencidas({ vencidas: 4, porInsistir: 4 })).toBe("Insistir ante el organismo");
    expect(pieDeVencidas({ vencidas: 4, porInsistir: 3 })).toBe("Falta insistir en 3");
    expect(pieDeVencidas({ vencidas: 4, porInsistir: 0 })).toBe("Con una insistencia sin terminar");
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

  it("los argumentos llevan el nombre del texto con que salió la carta y cuántos comparendos cubren", () => {
    expect(contarArgumentos([{ letra: "A", nombre: "Prescripción" }, { letra: "C", nombre: "Caducidad de la acción" }], varios)).toEqual([
      { letra: "A", nombre: "Prescripción", total: 1 },
      { letra: "C", nombre: "Caducidad de la acción", total: 2 },
    ]);
    expect(contarArgumentos([], varios)).toEqual([]);
  });
});
