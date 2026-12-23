// Cartas de mentira para las pruebas de DP 2.0: nombres, documentos y correos inventados.
import type { CartaPreparada, RenglonPreparado } from "@/lib/cartasDp";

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
