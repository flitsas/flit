// HU #15311 — lectura del formulario y textos de error del simulador (spec-ui-f6-simulador §4 y §8). Datos ficticios.
// Uso de ejemplo: errorAlSimular(new ApiError(429, "", { error: "limite_cotizaciones", retryAfterSeconds: 30 }), VALORES_VACIOS)
import { describe, expect, it } from "vitest";
import { ApiError } from "@/lib/api/types";
import {
  errorAlSimular,
  prepararSimulacion,
  VALORES_VACIOS,
  vendedorEfectivo,
  type ValoresSimulador,
} from "../simulador-textos";

const HAY = { tipo: true, gestora: true };
const con = (over: Partial<ValoresSimulador> = {}): ValoresSimulador => ({
  ...VALORES_VACIOS,
  placa: "XYZ000",
  tipoId: "t1",
  familia: "TRASPASO",
  gestoraId: "g1",
  ...over,
});
const doc = (tipo: string, numero: string) => ({ tipo, numero });
const errores = (over: Partial<ValoresSimulador>, hay = HAY) => prepararSimulacion(con(over), hay).errores;
const cuerpo = (over: Partial<ValoresSimulador>) => prepararSimulacion(con(over), HAY).cuerpo;

describe("prepararSimulacion", () => {
  it("quita espacios y guiones de la placa y la pasa a mayúsculas (regla 2)", () => {
    expect(cuerpo({ placa: " xyz-0 00 " })).toMatchObject({ plate: "XYZ000", procedureTypeId: "t1", companyTenantId: "g1" });
  });

  it.each([
    ["", "La simulación requiere placa."],
    [" - ", "La simulación requiere placa."],
    ["ABCDEFGH123456789", "Eso parece un VIN. La simulación requiere placa."],
    ["XY00", "La placa no es válida. Usa entre 5 y 7 letras y números."],
    ["XYZ00000", "La placa no es válida. Usa entre 5 y 7 letras y números."],
    ["XYZ.000", "La placa no es válida. Usa entre 5 y 7 letras y números."],
    ["ÑYZ000", "La placa no es válida. Usa entre 5 y 7 letras y números."],
  ])("placa «%s»: %s (A-3, A-4)", (placa, texto) => {
    expect(prepararSimulacion(con({ placa }), HAY)).toEqual({ cuerpo: null, errores: { placa: texto } });
  });

  it("exige tipo y gestora que sigan en su lista", () => {
    expect(errores({}, { tipo: false, gestora: false })).toEqual({
      tipo: "Elige un tipo de trámite.",
      gestora: "Elige una gestora.",
    });
  });

  it("un documento a medias o mal escrito es un error en su control (regla 3)", () => {
    expect(errores({ docVendedor: doc("CC", " ") })).toEqual({ docVendedorNumero: "Escribe el número de documento." });
    expect(errores({ docPropietario: doc("", "000111") })).toEqual({ docPropietarioTipo: "Elige el tipo de documento." });
    for (const numero of ["12", "1".repeat(21), "ABC_1", "-"]) {
      expect(errores({ docPropietario: doc("CC", numero) })).toEqual({
        docPropietarioNumero: "El número no es válido. Usa entre 3 y 20 letras y números.",
      });
    }
  });

  it.each([
    ["CC", "1.000.000", "Escribe el número sin puntos ni guiones."],
    ["CE", "1000-1", "Escribe el número sin puntos ni guiones."],
    ["NIT", "900.000.000", "Escribe el NIT sin puntos, guion ni dígito de verificación."],
    ["NIT", "900000000-1", "Escribe el NIT sin puntos, guion ni dígito de verificación."],
    ["NIT", "9000000001", "Escribe el NIT sin puntos, guion ni dígito de verificación."],
    ["NIT", "8000000001", "Escribe el NIT sin puntos, guion ni dígito de verificación."],
  ])("%s %s: %s (D-5)", (tipo, numero, texto) => {
    expect(errores({ docVendedor: doc(tipo, numero) })).toEqual({ docVendedorNumero: texto });
    expect(errores({ docPropietario: doc(tipo, numero) })).toEqual({ docPropietarioNumero: texto });
  });

  it.each([
    ["NIT", "900000000"],
    ["NIT", "1000000001"],
    ["CC", "9000000001"],
  ])("%s %s se acepta (D-5)", (type, number) => {
    expect(cuerpo({ docVendedor: doc(type, number) })?.sellerDocument).toEqual({ type, number });
  });

  it("envía los documentos normalizados y null si no se escribieron", () => {
    expect(cuerpo({ docVendedor: doc("PAS", " aa 0001 ") })).toMatchObject({
      sellerDocument: { type: "PAS", number: "AA0001" },
      buyerDocument: null,
    });
  });

  it("la venta vacía viaja null y un cero viaja 0 (A-7)", () => {
    expect(cuerpo({ venta: "" })?.saleCop).toBeNull();
    expect(cuerpo({ venta: "0" })?.saleCop).toBe(0);
    expect(cuerpo({ venta: "$ 30.000.000" })?.saleCop).toBe(30_000_000);
  });

  it("la venta con centavos o ilegible se rechaza, sin ejemplo numérico (A-7)", () => {
    expect(errores({ venta: "279.000,50" }).venta).toBe("Tiene centavos. Escribe pesos enteros.");
    expect(errores({ venta: "mucho" }).venta).toMatch(/^No se reconoce el valor\./);
    expect(errores({ venta: "mucho" }).venta).not.toMatch(/\d/);
    expect(errores({ venta: "1000000000000" }).venta).toBe("El valor máximo es 999.999.999.999.");
  });

  it("fuera de Traspaso no viaja nada del vendedor ni la venta (A-5)", () => {
    expect(cuerpo({ familia: "OTROS", docPropietario: doc("CC", "000111") })).toEqual({
      plate: "XYZ000",
      procedureTypeId: "t1",
      companyTenantId: "g1",
      buyerDocument: { type: "CC", number: "000111" },
    });
  });
});

describe("Vendedor y su documento (A-6)", () => {
  it.each([
    ["NIT", "juridica", false],
    ["CC", "natural", true],
    ["PPT", "natural", true],
  ] as const)("%s fija %s", (tipo, valor, natural) => {
    const valores = { docVendedor: doc(tipo, "900000001"), vendedor: "no_se" as const };
    expect(vendedorEfectivo(con(valores))).toEqual({ valor, fijado: true });
    expect(cuerpo(valores)?.sellerIsNaturalPerson).toBe(natural);
  });

  it("sin número manda la elección, y «No lo sé» viaja null", () => {
    expect(vendedorEfectivo(con({ docVendedor: doc("NIT", ""), vendedor: "natural" }))).toEqual({
      valor: "natural",
      fijado: false,
    });
    expect(cuerpo({ vendedor: "no_se" })?.sellerIsNaturalPerson).toBeNull();
    expect(cuerpo({ vendedor: "natural" })?.sellerIsNaturalPerson).toBe(true);
    expect(cuerpo({ vendedor: "juridica" })?.sellerIsNaturalPerson).toBe(false);
  });
});

describe("errorAlSimular (A-13)", () => {
  const error = (status: number, codigo?: string, extra = {}, valores = con()) =>
    errorAlSimular(new ApiError(status, "texto interno", codigo ? { error: codigo, ...extra } : null), valores);

  it.each([
    [422, "simulacion_requiere_placa", "La simulación requiere placa.", { campo: "placa" }],
    [422, "placa_invalida", "La placa no es válida. Usa entre 5 y 7 letras y números.", { campo: "placa" }],
    [422, "tipo_no_encontrado", "Ese tipo de trámite ya no existe. Elige otro.", { campo: "tipo", recargar: "tipos" }],
    [422, "tipo_inactivo", "Ese tipo de trámite está inactivo. Elige otro.", { campo: "tipo", recargar: "tipos" }],
    [422, "compania_no_encontrada", "Esa gestora ya no existe. Elige otra.", { campo: "gestora", recargar: "gestoras" }],
    [422, "compania_no_aplica", "Esa empresa no admite cotizaciones de trámites. Elige otra.", { campo: "gestora" }],
    [422, "vendedor_no_aplica", "Este trámite no usa datos del vendedor. Quítalos e inténtalo de nuevo.", {}],
    [422, "vendedor_inconsistente", "El tipo de vendedor no coincide con su documento.", { campo: "vendedor" }],
    [422, "monto_invalido", "Revisa el valor de venta. El máximo es 999.999.999.999.", { campo: "venta" }],
    [409, "cotizacion_en_curso", "Ya tienes una simulación en curso para esta placa. Espera a que termine.", {}],
    [422, "vehiculo_no_encontrado", "El vehículo no aparece en el RUNT. No se puede simular.", {}],
    [422, "total_fuera_de_rango", "El total supera el máximo permitido. Revisa el valor de venta.", {}],
    [503, "runt_no_disponible", "El RUNT no respondió. Intenta de nuevo en unos minutos.", {}],
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.", {}],
    [401, undefined, "Tu sesión expiró. Vuelve a iniciar sesión.", {}],
    [502, undefined, "No recibimos la respuesta. Inténtalo de nuevo en unos minutos.", {}],
    [504, undefined, "No recibimos la respuesta. Inténtalo de nuevo en unos minutos.", {}],
    [0, undefined, "No recibimos la respuesta. Inténtalo de nuevo en unos minutos.", {}],
    [500, "codigo_nuevo", "No pudimos simular la cotización. Inténtalo de nuevo.", {}],
  ])("%s %s", (status, codigo, mensaje, extra) => {
    expect(error(status, codigo)).toEqual({ mensaje, tono: "error", ...extra });
  });

  it("no habilitada es un aviso informativo", () => {
    expect(error(503, "cotizacion_no_habilitada")).toEqual({
      mensaje: "La cotización aún no está habilitada.",
      tono: "info",
    });
  });

  it("una respuesta cortada se trata como no recibida", () => {
    expect(errorAlSimular(new TypeError("network"), con()).mensaje).toMatch(/^No recibimos la respuesta/);
  });

  it.each([
    [1, "en 1 segundo.", 1],
    [30, "en 30 segundos.", 30],
    [59.2, "en 1 minuto.", 60],
    [61, "en 2 minutos.", 61],
    [0, "en 1 segundo.", 1],
  ])("429 con %s s: %s (A-14)", (retryAfterSeconds, texto, esperaSegundos) => {
    expect(error(429, "limite_cotizaciones", { retryAfterSeconds })).toEqual({
      mensaje: `Llegaste al límite de simulaciones. Inténtalo de nuevo ${texto}`,
      tono: "error",
      esperaSegundos,
    });
  });

  it.each([[undefined], ["30"], [-1], [null]])("429 con espera %s no inventa un tiempo (A-14)", (retryAfterSeconds) => {
    expect(error(429, "limite_cotizaciones", { retryAfterSeconds })).toEqual({
      mensaje: "Llegaste al límite de simulaciones. Inténtalo más tarde.",
      tono: "error",
    });
  });

  it("documento inválido: el foco va al que indica el servidor o al primero escrito", () => {
    const mensaje = "Revisa el tipo y el número de los documentos.";
    const ambos = con({ docVendedor: doc("CC", "000111"), docPropietario: doc("CC", "000222") });
    expect(error(422, "documento_invalido", {}, ambos)).toEqual({ mensaje, tono: "error", foco: "docVendedorNumero" });
    expect(error(422, "documento_invalido", { field: "buyerDocument" }, ambos).foco).toBe("docPropietarioNumero");
    expect(error(422, "documento_invalido", { field: "sellerDocument" }, ambos).foco).toBe("docVendedorNumero");
    expect(error(422, "documento_invalido", {}, con({ docPropietario: doc("CC", "000222") })).foco).toBe(
      "docPropietarioNumero",
    );
  });

  it("documento del propietario: el vendedor en Traspaso, el propietario en los demás (A-19)", () => {
    const codigo = "documento_propietario_requerido";
    expect(error(422, codigo)).toEqual({
      mensaje: "El RUNT pide el documento del vendedor, que es el propietario. Escríbelo e inténtalo de nuevo.",
      tono: "error",
      campo: "docVendedorTipo",
    });
    expect(error(422, codigo, {}, con({ docVendedor: doc("CC", "000111") })).campo).toBe("docVendedorNumero");
    expect(error(422, codigo, {}, con({ familia: "MATRICULAS" }))).toEqual({
      mensaje: "El RUNT pide el documento del propietario. Escríbelo e inténtalo de nuevo.",
      tono: "error",
      campo: "docPropietarioTipo",
    });
  });
});
