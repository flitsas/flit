"use client";

import { ChipFiltro, EMBUDO_CLS } from "@flit/ui/ChipsFiltro";
import { rutaKit } from "@flit/ui/iconos-mapas";

/** Disco del kit por tono (el mismo color que la etiqueta de esa ventana o plazo en la tabla). */
const DISCO = {
  success: rutaKit("estado-aprobado"),
  warning: rutaKit("estado-revocado"),
  danger: rutaKit("estado-rechazado"),
  info: rutaKit("estado-preparado"),
  neutral: rutaKit("estado-borrador"),
};

/** Frente 7: las cinco tarjetas de la bandeja. Las tres primeras filtran por ventana de descuento; las dos últimas, por plazo legal. */
const TARJETAS = [
  { id: "Descuento50", tipo: "ventana", texto: "Con 50 %", disco: DISCO.success },
  { id: "Descuento25", tipo: "ventana", texto: "Con 25 %", disco: DISCO.warning },
  { id: "SinDescuento", tipo: "ventana", texto: "Sin descuento", disco: DISCO.neutral },
  { id: "Caducado", tipo: "plazo", texto: "Caducado", disco: DISCO.danger },
  { id: "Prescrito", tipo: "plazo", texto: "Prescrito", disco: DISCO.info },
] as const;

/**
 * Frente 7: reemplaza al embudo de «estados legales» (Sin notificación · En tiempo · Vencido · Caducado · Prescrito), cuyo
 * «Vencido» se leía como contradicción junto a un descuento vigente. Mismo embudo del kit que Trámites. Clic elige;
 * segundo clic suelta. Sin conteo todavía se pinta un guion: un 0 diría que no hay comparendos.
 */
export function TarjetasBandeja({
  ventanas,
  estadosLegales,
  ventanaElegida,
  plazoElegido,
  onVentana,
  onPlazo,
}: {
  /** `ventanasDescuento` de los contadores (null mientras carga o si el servidor aún no lo manda). */
  ventanas: Record<string, number> | null;
  /** `estadosLegales` de los contadores: de ahí salen Caducado y Prescrito. */
  estadosLegales: Record<string, number> | null;
  ventanaElegida: string;
  plazoElegido: string;
  onVentana: (ventana: string) => void;
  onPlazo: (plazo: string) => void;
}) {
  return (
    <div role="group" aria-label="Descuento y plazo legal de los comparendos" className={EMBUDO_CLS}>
      {TARJETAS.map((t) => {
        const activo = (t.tipo === "ventana" ? ventanaElegida : plazoElegido) === t.id;
        const conteo = (t.tipo === "ventana" ? ventanas : estadosLegales)?.[t.id];
        return (
          <ChipFiltro
            key={t.id}
            activo={activo}
            aria-label={conteo === undefined ? t.texto : `${t.texto}: ${conteo} comparendo${conteo === 1 ? "" : "s"}`}
            onClick={() => (t.tipo === "ventana" ? onVentana(activo ? "" : t.id) : onPlazo(activo ? "" : t.id))}
            cifra={conteo === undefined ? "—" : conteo.toLocaleString("es-CO")}
            // En celular (casillas de 86 px) «Sin descuento» se parte en dos líneas: todas reservan dos, así las cifras quedan alineadas.
            etiqueta={<span className="block max-sm:min-h-8">{t.texto}</span>}
            icono={t.disco}
          />
        );
      })}
    </div>
  );
}
