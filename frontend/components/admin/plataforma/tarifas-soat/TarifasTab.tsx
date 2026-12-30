"use client";

import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useCallback, useId, useRef, type ReactNode } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import {
  EditorMontos,
  type ColumnaMontos,
  type EstadoEdicion,
  type TextosEditor,
} from "@/components/admin/montos-anuales/EditorMontos";
import { SelectorAnio } from "@/components/admin/montos-anuales/SelectorAnio";
import { describirError, type AvisoError } from "@/components/admin/montos-anuales/textos";
import { TituloPanel } from "@/components/admin/montos-anuales/TituloPanel";
import type { CambioMonto, FilaMonto } from "@/components/admin/montos-anuales/useMontosEditables";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { StatusBadge } from "@/components/atom/StatusBadge";
import {
  guardarTarifasSoat,
  leerTarifasSoat,
  MAX_CAMBIOS_TARIFAS_SOAT,
  type SoatBand,
  type SoatTariffClass,
  type SoatTariffYear,
} from "@/lib/api/admin-plataforma-tarifas-soat";
import { describirRango, SIN_PERMISO_SOAT } from "./tramos-ui";

type Fila = FilaMonto & { clase: SoatTariffClass; tramo: SoatBand };

const nombreClase = (c: SoatTariffClass) => `${c.code} · ${c.name}`;
const claveDe = (claseId: string, tramoId: string) => `${claseId}_${tramoId}`;

/** Cada clase activa por cada tramo activo, más lo que tenga valor guardado aunque su clase o tramo esté inactivo. */
function filasDe({ classes, bands, items }: SoatTariffYear): Fila[] {
  const guardadas = new Map(items.map((i) => [claveDe(i.vehicleTariffClassId, i.soatDisplacementBandId), i]));
  const tramos = [...bands].sort((a, b) => a.minCc - b.minCc);
  return classes.flatMap((clase) =>
    tramos.flatMap((tramo) => {
      const clave = claveDe(clase.id, tramo.id);
      const guardada = guardadas.get(clave);
      const editable = clase.isActive && tramo.isActive;
      if (!editable && !guardada) return [];
      return [
        {
          clave,
          nombre: `${nombreClase(clase)}, ${tramo.name}`,
          guardado: guardada?.amountCop ?? null,
          rowVersion: guardada?.rowVersion ?? null,
          editable,
          clase,
          tramo,
        },
      ];
    }),
  );
}

const conEstado = (texto: string, activo: boolean, etiqueta: string): ReactNode =>
  activo ? (
    texto
  ) : (
    <span className="inline-flex flex-wrap items-center gap-2">
      <span>{texto}</span>
      <StatusBadge label={etiqueta} tone="neutral" />
    </span>
  );

const COLUMNAS: readonly (ColumnaMontos<Fila> | "valor")[] = [
  {
    id: "clase",
    encabezado: "Clase",
    filtro: "seleccion",
    texto: (f) => nombreClase(f.clase),
    celda: (f) => conEstado(nombreClase(f.clase), f.clase.isActive, "Inactiva"),
  },
  {
    id: "tramo",
    encabezado: "Tramo",
    filtro: "seleccion",
    texto: (f) => f.tramo.name,
    celda: (f) => (
      <div className="min-w-0 max-lg:[overflow-wrap:anywhere] lg:[overflow-wrap:break-word]">
        {conEstado(f.tramo.name, f.tramo.isActive, "Inactivo")}
        <p className={HINT_CLS}>{describirRango(f.tramo)}</p>
      </div>
    ),
  },
  "valor",
];

const CLASE_NO_DISPONIBLE: AvisoError = {
  texto: "Una de las clases ya no está disponible. Recarga para ver las actuales.",
  recargar: true,
};
const TRAMO_NO_DISPONIBLE: AvisoError = {
  texto: "Uno de los tramos ya no está disponible. Recarga para ver los actuales.",
  recargar: true,
};
const ERRORES = new Map<string, AvisoError>([
  [
    "conflicto_concurrencia",
    {
      texto: "Otra persona cambió estas tarifas. Recarga para ver las actuales.",
      nota: "Lo que escribiste se conserva.",
      recargar: true,
    },
  ],
  ["clase_inactiva", CLASE_NO_DISPONIBLE],
  ["clase_no_encontrada", CLASE_NO_DISPONIBLE],
  ["tramo_inactivo", TRAMO_NO_DISPONIBLE],
  ["tramo_no_encontrado", TRAMO_NO_DISPONIBLE],
  ["monto_invalido", { texto: "Hay un valor que no es válido. Usa pesos enteros de 1 a 999.999.999.999." }],
]);
const describir = (generico: string) => (err: unknown) =>
  describirError(err, { propios: ERRORES, sinPermiso: SIN_PERMISO_SOAT, generico });
const errorLectura = describir("No se pudieron cargar las tarifas SOAT.");
const errorGuardado = describir("No se pudieron guardar las tarifas. Inténtalo de nuevo.");

const textosDe = (anio: number): TextosEditor => ({
  ariaLabel: `Tarifas SOAT ${anio}`,
  leyenda: "Vacío: la renovación sale No disponible. El valor mínimo es 1.",
  exito: "Tarifas SOAT guardadas.",
  errorLectura,
  errorGuardado,
});

/** Prima de renovación por clase, tramo y año (HU #15300 §4). El año va en la URL. */
export function TarifasTab({
  edicion,
  onEdicion,
  visible,
  version,
  onGuardadas,
  onIrATramos,
}: {
  edicion: EstadoEdicion;
  onEdicion: (edicion: EstadoEdicion) => void;
  visible: boolean;
  /** Al cambiar, relee las tarifas porque cambió un tramo. */
  version: number;
  onGuardadas: () => void;
  onIrATramos: () => void;
}) {
  const router = useRouter();
  const pedido = useSearchParams().get("year");
  const idTitulo = useId();
  const tituloRef = useRef<HTMLHeadingElement>(null);
  const enfocarTitulo = () => tituloRef.current?.focus();

  const llevarALaUrl = useCallback(
    (anio: number) => {
      const url = new URL(window.location.href);
      url.searchParams.set("year", String(anio));
      router.replace(`${url.pathname}${url.search}`, { scroll: false });
    },
    [router],
  );

  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-4">
      <TituloPanel
        id={idTitulo}
        tituloRef={tituloRef}
        ayuda="Prima de renovación en pesos. Si una clase no usa un tramo, déjalo vacío."
      >
        Tarifas
      </TituloPanel>
      <SelectorAnio
        pedido={pedido}
        onElegido={llevarALaUrl}
        pendientes={edicion.cambios.length}
        ocupado={edicion.ocupado}
        onReintentar={enfocarTitulo}
      >
        {(anio, releerAnios) => (
          <TarifasDelAnio
            key={anio}
            anio={anio}
            visible={visible}
            version={version}
            onEstado={onEdicion}
            onGuardado={onGuardadas}
            onReleerAnios={releerAnios}
            onEnfocarTitulo={enfocarTitulo}
            onIrATramos={onIrATramos}
          />
        )}
      </SelectorAnio>
    </section>
  );
}

function TarifasDelAnio({
  anio,
  onIrATramos,
  ...editor
}: {
  anio: number;
  visible: boolean;
  version: number;
  onEstado: (estado: EstadoEdicion) => void;
  onGuardado: () => void;
  onReleerAnios: () => void;
  onEnfocarTitulo: () => void;
  onIrATramos: () => void;
}) {
  const leer = useCallback((signal: AbortSignal) => leerTarifasSoat(anio, signal), [anio]);
  const guardar = useCallback(
    (cambios: CambioMonto<Fila>[]) =>
      guardarTarifasSoat(
        anio,
        cambios.map(({ fila, valor }) => ({
          vehicleTariffClassId: fila.clase.id,
          soatDisplacementBandId: fila.tramo.id,
          amountCop: valor,
          rowVersion: fila.rowVersion,
        })),
      ),
    [anio],
  );

  /** Lo primero que falta para poder cargar tarifas, con su salida. */
  function faltante({ bands, classes }: SoatTariffYear): { mensaje: string; accion: ReactNode } | null {
    const irATramos = (
      <Button size="sm" onClick={onIrATramos}>
        Ir a Tramos
      </Button>
    );
    if (bands.length === 0) return { mensaje: "Crea primero los tramos de cilindraje.", accion: irATramos };
    if (!bands.some((b) => b.isActive)) {
      return { mensaje: "No hay tramos activos. Crea uno o reactívalo.", accion: irATramos };
    }
    if (!classes.some((c) => c.isActive)) {
      return {
        mensaje: "No hay clases activas. Revísalas en Plataforma, Clases de tarifario.",
        accion: (
          <Link href="/admin/plataforma/clases-tarifario" className={buttonClass({ size: "sm" })}>
            Ir a Clases de tarifario
          </Link>
        ),
      };
    }
    return null;
  }

  return (
    <EditorMontos
      {...editor}
      leer={leer}
      guardar={guardar}
      filasDe={filasDe}
      columnas={COLUMNAS}
      minimo={1}
      maximoCambios={MAX_CAMBIOS_TARIFAS_SOAT}
      clavePaginacion="plataforma.tarifas-soat.tarifas"
      minWidth={760}
      textos={textosDe(anio)}
      aviso={(datos) => {
        const falta = faltante(datos);
        if (!falta && datos.items.length > 0) return null;
        return (
          <InlineAlert tone="info" vivo={false}>
            <p>{falta?.mensaje ?? `Aún no hay tarifas SOAT para ${anio}. La renovación saldrá como No disponible.`}</p>
            {falta && <div className="mt-2">{falta.accion}</div>}
          </InlineAlert>
        );
      }}
      vacio={(datos) => faltante(datos) ?? { mensaje: "No hay combinaciones de clase y tramo para mostrar." }}
    />
  );
}
