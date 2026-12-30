"use client";

import { useCallback, useEffect, useId, useRef, useState } from "react";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  EditorMontos,
  SIN_EDICION,
  type ColumnaMontos,
  type TextosEditor,
} from "@/components/admin/montos-anuales/EditorMontos";
import { SelectorAnio } from "@/components/admin/montos-anuales/SelectorAnio";
import { describirError, type AvisoError } from "@/components/admin/montos-anuales/textos";
import { TituloPanel } from "@/components/admin/montos-anuales/TituloPanel";
import type { CambioMonto, FilaMonto } from "@/components/admin/montos-anuales/useMontosEditables";
import {
  guardarServicioFlit,
  leerServicioFlit,
  MAX_CAMBIOS_SERVICIO_FLIT,
  type FlitServiceTariff,
  type FlitServiceTariffYear,
} from "@/lib/api/admin-company-flit-service";
import { familiaLabel } from "@/lib/api/types/familia-labels";
import { formatFechaHora } from "@/lib/format/date";

type Fila = FilaMonto & { tipo: FlitServiceTariff };

const filasDe = (datos: FlitServiceTariffYear): Fila[] =>
  datos.items.map((tipo) => ({
    clave: tipo.procedureTypeId,
    nombre: tipo.name,
    guardado: tipo.amountCop,
    rowVersion: tipo.rowVersion,
    editable: tipo.isActive,
    tipo,
  }));

const COLUMNAS: readonly (ColumnaMontos<Fila> | "valor")[] = [
  {
    id: "tipo",
    encabezado: "Tipo",
    filtro: "texto",
    texto: (f) => f.nombre,
    celda: (f) =>
      f.editable ? (
        f.nombre
      ) : (
        <span className="inline-flex flex-wrap items-center gap-2">
          {f.nombre}
          <StatusBadge label="Inactivo" tone="neutral" />
        </span>
      ),
  },
  { id: "familia", encabezado: "Familia", filtro: "seleccion", texto: (f) => familiaLabel(f.tipo.family) },
  "valor",
  { id: "actualizado", encabezado: "Actualizado", filtro: "texto", texto: (f) => formatFechaHora(f.tipo.updatedAt) },
];

const TIPO_NO_DISPONIBLE: AvisoError = {
  texto: "Uno de los tipos de trámite ya no está disponible. Recarga para ver los actuales.",
  recargar: true,
};
const ERRORES = new Map<string, AvisoError>([
  [
    "conflicto_concurrencia",
    {
      texto: "Otra persona cambió estos valores. Recarga para ver los actuales.",
      nota: "Lo que escribiste se conserva.",
      recargar: true,
    },
  ],
  ["compania_no_encontrada", { texto: "No se encontró la compañía.", sinReintento: true }],
  [
    "compania_no_aplica",
    {
      texto: "Esta compañía es de Persona Natural. Sus tarifas se administran en Plataforma, Persona Natural.",
      sinReintento: true,
    },
  ],
  ["tipo_inactivo", TIPO_NO_DISPONIBLE],
  ["tipo_no_encontrado", TIPO_NO_DISPONIBLE],
  ["monto_invalido", { texto: "Hay un valor que no es válido. Usa pesos enteros de 0 a 999.999.999.999." }],
]);
const describir = (generico: string) => (err: unknown) =>
  describirError(err, {
    propios: ERRORES,
    sinPermiso: "No tienes permiso para administrar el servicio FLIT.",
    generico,
  });
const errorLectura = describir("No se pudieron cargar los valores del servicio FLIT.");
const errorGuardado = describir("No se pudieron guardar los valores. Inténtalo de nuevo.");

const textosDe = (anio: number): TextosEditor => ({
  ariaLabel: `Servicio FLIT ${anio}`,
  leyenda: "Vacío: No disponible en la cotización. 0: sin costo.",
  exito: "Valores del servicio FLIT guardados.",
  errorLectura,
  errorGuardado,
});

/**
 * Pestaña Servicio FLIT de la ficha de la compañía: lo que FLIT le cobra por tipo de trámite y año (HU #15299). Lleva
 * `key={tenantId}` para no mostrar valores de otra compañía. Guarda por su cuenta, fuera de «Guardar todo».
 */
export function FlitServiceTariffsPanel({
  tenantId,
  visible,
  onEstado,
}: {
  tenantId: string;
  /** La pestaña está a la vista; oculta conserva lo escrito y no mueve el foco. */
  visible: boolean;
  /** Avisa los cambios sin guardar, para que la página pregunte antes de salir. */
  onEstado?: (pendientes: number, guardando: boolean) => void;
}) {
  const idTitulo = useId();
  const tituloRef = useRef<HTMLHeadingElement>(null);
  const enfocarTitulo = () => tituloRef.current?.focus();
  const [edicion, setEdicion] = useState(SIN_EDICION);
  const pendientes = edicion.cambios.length;
  const { guardando, ocupado } = edicion;

  useEffect(() => onEstado?.(pendientes, guardando), [onEstado, pendientes, guardando]);
  useEffect(() => () => onEstado?.(0, false), [onEstado]);

  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-4">
      <TituloPanel
        id={idTitulo}
        tituloRef={tituloRef}
        ayuda="Lo que FLIT cobra a esta compañía por cada tipo de trámite en el año. No cambia según el organismo."
      >
        Servicio FLIT
      </TituloPanel>
      <SelectorAnio pendientes={pendientes} ocupado={ocupado} onReintentar={enfocarTitulo}>
        {(anio, releerAnios) => (
          <ServicioDelAnio
            key={anio}
            tenantId={tenantId}
            anio={anio}
            visible={visible}
            onEstado={setEdicion}
            onReleerAnios={releerAnios}
            onEnfocarTitulo={enfocarTitulo}
          />
        )}
      </SelectorAnio>
    </section>
  );
}

function ServicioDelAnio({
  tenantId,
  anio,
  visible,
  onEstado,
  onReleerAnios,
  onEnfocarTitulo,
}: {
  tenantId: string;
  anio: number;
  visible: boolean;
  onEstado: (estado: typeof SIN_EDICION) => void;
  onReleerAnios: () => void;
  onEnfocarTitulo: () => void;
}) {
  const leer = useCallback((signal: AbortSignal) => leerServicioFlit(tenantId, anio, signal), [tenantId, anio]);
  const guardar = useCallback(
    (cambios: CambioMonto<Fila>[]) =>
      guardarServicioFlit(
        tenantId,
        anio,
        cambios.map(({ fila, valor }) => ({ procedureTypeId: fila.clave, amountCop: valor, rowVersion: fila.rowVersion })),
      ),
    [tenantId, anio],
  );

  return (
    <EditorMontos
      leer={leer}
      guardar={guardar}
      filasDe={filasDe}
      columnas={COLUMNAS}
      minimo={0}
      maximoCambios={MAX_CAMBIOS_SERVICIO_FLIT}
      clavePaginacion="companias.servicio-flit"
      minWidth={860}
      textos={textosDe(anio)}
      aviso={(_, filas) =>
        filas.every((f) => f.guardado === null) && (
          <InlineAlert tone="info" vivo={false}>
            {`Aún no hay valores para ${anio}. Los trámites de esta compañía mostrarán el servicio FLIT como No disponible.`}
          </InlineAlert>
        )
      }
      vacio={() => ({ mensaje: "No hay tipos de trámite activos." })}
      visible={visible}
      onEstado={onEstado}
      onReleerAnios={onReleerAnios}
      onEnfocarTitulo={onEnfocarTitulo}
    />
  );
}
