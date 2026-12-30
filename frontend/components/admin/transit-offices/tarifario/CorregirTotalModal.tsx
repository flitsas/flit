"use client";

import { useId, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { ListaDefinicion } from "@flit/ui/ListaDefinicion";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { codigoError, corregirTotalTarifario, type OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { CampoPesos } from "./CampoPesos";
import { errorFila } from "./error-registro";
import { interpretarPesos } from "./interpretar-pesos";
import {
  COLUMNAS_TARIFARIO,
  esCotizable,
  nombreFila,
  seUsaAlCotizar,
  type ColumnaTarifario,
} from "./columnas-tarifario";

type IdColumna = ColumnaTarifario["id"];
type Valores = Partial<Record<IdColumna, string>>;
type Errores = Partial<Record<IdColumna | "general", string>>;

const TOTAL_VACIO = "Escribe el TOTAL en pesos.";

/** Errores del servidor que van junto a su campo. */
const ERRORES_CAMPO = new Map<string, Errores>([
  ["total_obligatorio", { totalCop: TOTAL_VACIO }],
  ["total_invalido", { totalCop: "El TOTAL debe ser un número entero de 0 en adelante." }],
]);

const columnasDe = (letras: string) => COLUMNAS_TARIFARIO.filter((c) => letras.includes(c.letra));
const IDENTIFICACION = columnasDe("ABCDF");
const CONCEPTOS = columnasDe("GHIJKLMNOP");
const CALCULADOS = columnasDe("RS");
const DOCUMENTO = columnasDe("ETU");

const valoresDe = (fila: OtTariffRow): Valores => ({ totalCop: fila.totalCop === null ? "" : String(fila.totalCop) });

/** Comprueba el formulario antes de llamar al servidor. */
function validar(valores: Valores, fila: OtTariffRow): Errores | null {
  const total = interpretarPesos(valores.totalCop ?? "");
  if (total.tipo === "vacio") return { totalCop: TOTAL_VACIO };
  if (total.tipo === "error") return { totalCop: total.mensaje };
  if (total.valor === fila.totalCop) return { totalCop: "No hay cambios por guardar." };
  return null;
}

function Seccion({ titulo, children }: { titulo: string; children: ReactNode }) {
  const id = useId();
  return (
    <section aria-labelledby={id} className="flex min-w-0 flex-col gap-2">
      <h3 id={id} className="text-sm font-semibold text-[color:var(--di-heading)]">
        {titulo}
      </h3>
      {children}
    </section>
  );
}

function Lectura({ columnas, fila }: { columnas: ColumnaTarifario[]; fila: OtTariffRow }) {
  return <ListaDefinicion columnas={2} items={columnas.map((c) => ({ termino: c.encabezado, valor: c.texto(fila) }))} />;
}

/**
 * Corrige el TOTAL de una fila (HU #15296 §6). Solo se usa con un servidor que aún no publica las rutas de filas; con ellas,
 * el TOTAL se corrige en `FilaTarifarioFormModal`.
 */
export function CorregirTotalModal({
  transitOfficeId,
  anio,
  fila,
  onClose,
  onGuardada,
  onRecargar,
  onSinAcceso,
}: {
  transitOfficeId: string;
  anio: number;
  fila: OtTariffRow;
  onClose: () => void;
  onGuardada: (guardada: OtTariffRow) => void;
  /** Cierra y vuelve a leer las filas. */
  onRecargar: () => void;
  /** Se cerró después de que el servidor negara el permiso. */
  onSinAcceso: () => void;
}) {
  const id = useId();
  const [valores, setValores] = useState<Valores>(() => valoresDe(fila));
  const [errores, setErrores] = useState<Errores>({});
  const [obsoleta, setObsoleta] = useState(false);
  const [sinPermiso, setSinPermiso] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const totalRef = useRef<HTMLInputElement>(null);
  const cerrar = sinPermiso ? onSinAcceso : onClose;

  async function guardar(e: FormEvent) {
    e.preventDefault();
    if (guardando || obsoleta) return;
    const invalidos = validar(valores, fila);
    setErrores(invalidos ?? {});
    const total = interpretarPesos(valores.totalCop ?? "");
    if (invalidos || total.tipo !== "valido") return totalRef.current?.focus();
    setGuardando(true);
    try {
      onGuardada(
        await corregirTotalTarifario(transitOfficeId, anio, fila.id, { totalCop: total.valor, rowVersion: fila.rowVersion }),
      );
    } catch (err) {
      setGuardando(false);
      const deCampo = ERRORES_CAMPO.get(codigoError(err) ?? "");
      const general = errorFila(err, "No se pudo actualizar el TOTAL. Inténtalo de nuevo.");
      setObsoleta(general.obsoleto);
      setSinPermiso(general.sinPermiso);
      setErrores(deCampo ?? { general: general.mensaje });
      if (deCampo) totalRef.current?.focus();
    }
  }

  return (
    <Modal
      open
      onClose={cerrar}
      busy={guardando}
      size="xl"
      title="Editar TOTAL"
      description={nombreFila(fila)}
      footer={
        <div className="flex flex-col gap-3">
          {errores.general && <InlineAlert tone="error">{errores.general}</InlineAlert>}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={cerrar} disabled={guardando}>
              Cancelar
            </Button>
            {obsoleta ? (
              <Button onClick={onRecargar}>Cerrar y recargar</Button>
            ) : (
              <Button type="submit" form={`${id}-form`} cargando={guardando}>
                Guardar
              </Button>
            )}
          </div>
        </div>
      }
    >
      <form id={`${id}-form`} onSubmit={(e) => void guardar(e)} noValidate className="flex flex-col gap-6">
        <Seccion titulo="Identificación">
          <Lectura columnas={IDENTIFICACION} fila={fila} />
        </Seccion>
        <Seccion titulo="Conceptos">
          <Lectura columnas={CONCEPTOS} fila={fila} />
        </Seccion>
        <Seccion titulo="Total y control">
          {!esCotizable(fila) && !seUsaAlCotizar(fila) && (
            <InlineAlert tone="info" vivo={false}>
              Puedes corregir el TOTAL, pero esta fila no se usa al cotizar.
            </InlineAlert>
          )}
          <div className="grid gap-x-6 gap-y-4 sm:grid-cols-2">
            <CampoPesos
              id={`${id}-total`}
              etiqueta="TOTAL (pesos)"
              valor={valores.totalCop ?? ""}
              onChange={(totalCop) => {
                setValores((v) => ({ ...v, totalCop }));
                setErrores((e) => ({ ...e, totalCop: undefined }));
              }}
              onError={(totalCop) => setErrores((e) => ({ ...e, totalCop }))}
              ayuda="Pesos enteros, sin centavos. Con 0 la tarifa queda No disponible."
              error={errores.totalCop}
              obligatorio
              soloLectura={guardando}
              campoRef={totalRef}
            />
            <div>
              <Lectura columnas={CALCULADOS} fila={fila} />
              <p className={HINT_CLS}>El servidor los calcula al guardar.</p>
            </div>
          </div>
        </Seccion>
        <Seccion titulo="Documento">
          <Lectura columnas={DOCUMENTO} fila={fila} />
        </Seccion>
      </form>
    </Modal>
  );
}
