import { describe, expect, it } from "vitest";
import {
  haceHabiles,
  admiteRespuesta, buscarRenglones, erroresRadicacion, erroresRespuestaCarta, marcar, marcasIniciales, medioInicial, respuestasMarcadas, resumenMarcas, seDescarta, textoQuedanLibres,
} from "@/lib/gestionCarta";
import { renglonCarta } from "./cartas-ejemplo";

const pdf = new File(["%PDF"], "respuesta.pdf", { type: "application/pdf" });
const tres = [renglonCarta(1), renglonCarta(2), renglonCarta(3)];

describe("registrar la respuesta por comparendo", () => {
  it("admiten respuesta los que esperan, los que contestaron sin resolver y los que dejaron de aparecer", () => {
    expect(admiteRespuesta(renglonCarta(1))).toBe(true);
    expect(admiteRespuesta(renglonCarta(1, { sentido: "SinFondo" }))).toBe(true);
    expect(admiteRespuesta(renglonCarta(1, { estado: "Respondido", sentido: "FavorablePorConfirmar", respuestaAutomatica: true }))).toBe(true);
    // La dedujo FLIT y ya se confirmó: lo que diga el organismo la reemplaza.
    expect(admiteRespuesta(renglonCarta(1, { estado: "Respondido", sentido: "Favorable", respuestaAutomatica: true }))).toBe(true);
    expect(admiteRespuesta(renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }))).toBe(false);
    expect(admiteRespuesta(renglonCarta(1, { estado: "PorRadicar" }))).toBe(false);
  });

  it("lo que no se marca no viaja y se dice que queda como está", () => {
    expect(respuestasMarcadas(tres, {})).toEqual([]);
    const m = marcar(marcar({}, ["c1", "c2"], "Favorable"), ["c2"], "SinFondo");
    expect(respuestasMarcadas(tres, m)).toEqual([{ comparendoId: "c1", sentido: "Favorable" }, { comparendoId: "c2", sentido: "SinFondo" }]);
    expect(resumenMarcas(tres, m)).toBe("1 favorable y 1 sin respuesta de fondo. El otro queda como está.");
    expect(resumenMarcas(tres, marcar(m, ["c1"], null))).toBe("1 sin respuesta de fondo. Los otros 2 quedan como están.");
    expect(resumenMarcas(tres, marcar({}, ["c1", "c2", "c3"], "Desfavorable"))).toBe("3 desfavorables.");
    // Un comparendo que ya no está por responder (lo registró otra persona) no viaja aunque estuviera marcado.
    expect(respuestasMarcadas(tres.slice(1), m)).toEqual([{ comparendoId: "c2", sentido: "SinFondo" }]);
  });

  it("se puede pegar la lista del organismo, y dice cuáles no están en la carta", () => {
    expect(buscarRenglones(tres, " ")).toEqual({ encontrados: tres, faltan: [] });
    expect(buscarRenglones(tres, "abc002").encontrados.map((r) => r.comparendoId)).toEqual(["c2"]);
    const { encontrados, faltan } = buscarRenglones(tres, "ABC003, abc001;\n99999999 abc001");
    expect(encontrados.map((r) => r.comparendoId)).toEqual(["c1", "c3"]);
    expect(faltan).toEqual(["99999999"]);
  });

  it("la sugerencia del correo se marca sola solo con un comparendo", () => {
    expect(marcasIniciales([tres[0]], "Desfavorable")).toEqual({ c1: "Desfavorable" });
    expect(marcasIniciales(tres, "Desfavorable")).toEqual({});
    expect(marcasIniciales([tres[0]], "FavorablePorConfirmar")).toEqual({});
  });

  it("pide radicado, fecha válida, PDF y al menos un comparendo", () => {
    const f = { radicadoOt: "R-1", fecha: "2026-12-10", archivo: pdf };
    expect(erroresRespuestaCarta(f, 1, "2026-12-01", "2026-12-23", false)).toEqual([]);
    expect(erroresRespuestaCarta({ radicadoOt: " ", fecha: "", archivo: null }, 0, null, "2026-12-23", false)).toHaveLength(4);
    expect(erroresRespuestaCarta({ ...f, fecha: "2026-11-30" }, 1, "2026-12-01", "2026-12-23", false)).toHaveLength(1);
    expect(erroresRespuestaCarta({ ...f, fecha: "2026-12-24" }, 1, "2026-12-01", "2026-12-23", false)).toHaveLength(1);
    expect(erroresRespuestaCarta({ ...f, archivo: new File([""], "x.png", { type: "image/png" }) }, 1, null, "2026-12-23", false)).toEqual(["La respuesta debe ser un PDF."]);
    expect(erroresRespuestaCarta({ ...f, archivo: null }, 1, null, "2026-12-23", true)).toEqual([]);
  });
});

describe("radicar y descartar", () => {
  it("propone el medio del organismo; el correo no es un medio a mano", () => {
    expect(medioInicial("CorreoCertificado")).toBe("CorreoCertificado");
    expect(medioInicial("Correo")).toBe("Portal");
  });

  it("exige la constancia; no acepta una fecha anterior a la carta ni futura, ni un archivo que no se pueda ver", () => {
    const d = { fecha: "2026-12-10", radicadoOrganismo: "R-9", medio: "Portal" as const, soporte: pdf };
    expect(erroresRadicacion(d, "2026-12-01", "2026-12-23")).toEqual([]);
    expect(erroresRadicacion({ ...d, soporte: null }, "2026-12-01", "2026-12-23")).toEqual(["Adjunta la constancia de la radicación."]);
    expect(erroresRadicacion({ ...d, fecha: "2026-11-30" }, "2026-12-01", "2026-12-23")).toHaveLength(1);
    expect(erroresRadicacion({ ...d, fecha: "2026-12-24" }, "2026-12-01", "2026-12-23")).toHaveLength(1);
    expect(erroresRadicacion({ ...d, radicadoOrganismo: " " }, "2026-12-01", "2026-12-23")).toHaveLength(1);
    expect(erroresRadicacion({ ...d, soporte: new File([""], "x.zip", { type: "application/zip" }) }, "2026-12-01", "2026-12-23")).toHaveLength(1);
  });

  it("solo se descarta la que nunca llegó", () => {
    expect(["EnPreparacion", "Enviando", "PorRadicar", "Enviada", "EnvioFallido", "Descartada"].filter(seDescarta)).toEqual(["PorRadicar", "EnvioFallido"]);
    expect(textoQuedanLibres(1)).toBe("Su comparendo queda libre");
    expect(textoQuedanLibres(12)).toBe("Sus 12 comparendos quedan libres");
  });
});

it("cuánto hace que venció el plazo, en días hábiles", () => {
  expect([0, 1, 3].map(haceHabiles)).toEqual(["", ", hace 1 día hábil", ", hace 3 días hábiles"]);
});
