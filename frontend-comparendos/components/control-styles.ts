/**
 * Estilo ÚNICO de los controles de la fila de filtros del listado de trámites: búsqueda, Periodo,
 * + Filtro, Columnas, prioritarios y Actualizar.
 *
 * Existe porque esa fila tenía la misma cadena de clases copiada en tres sitios —`FILTRO_BTN_CLS` y
 * `COLS_BTN_CLS` en `TramitesFiltrosBar`, `CONTROL_CLS` en `TramitesListToolbar`— y las copias
 * fueron divergiendo: tres colores de texto distintos para controles que hacen lo mismo, y
 * "Columnas" sin altura fija, así que no medía los 36px de los demás y se veía descuadrada.
 *
 * Regla de color: **el azul significa "este control tiene algo aplicado", y nada más.** En reposo
 * todos los controles son neutros. Antes "Columnas" venía azul de fábrica, con lo que el mismo azul
 * que en "Periodo" quería decir "hay un filtro activo" en "Columnas" no quería decir nada.
 */

/** Control en reposo: 36px de alto, texto de 12px semibold, borde y fondo neutros. */
export const TRAMITES_CONTROL_CLS =
  'inline-flex h-9 shrink-0 items-center gap-1.5 whitespace-nowrap rounded-full border-0 ' +
  'bg-[color:var(--kit-tinta)] px-4 text-sm font-semibold text-white transition ' +
  'hover:brightness-90 focus:outline-none focus-visible:outline-2 focus-visible:outline-offset-2 ' +
  'focus-visible:outline-[var(--kit-azul-relleno)] disabled:cursor-not-allowed disabled:opacity-50 ' +
  // En oscuro la tarjeta es del mismo color que el botón: el mismo aro de `Button` del kit lo separa.
  'dark:shadow-[inset_0_0_0_1px_#3a5688]';

/**
 * Marcado de "tiene algo aplicado": borde de marca y texto en el azul OSCURECIDO (`#3B4FD6`), no en
 * el `#557EFF` puro — sobre blanco el puro se queda en 3.7:1 y este es texto pequeño.
 * Se concatena al de reposo, que ya aporta la geometría.
 */
export const TRAMITES_CONTROL_ACTIVO_CLS = 'bg-[color:var(--kit-azul-relleno)]! text-white! dark:shadow-none!';

/** Clase del control según tenga o no algo aplicado. */
export function controlCls(activo: boolean): string {
  return activo ? `${TRAMITES_CONTROL_CLS} ${TRAMITES_CONTROL_ACTIVO_CLS}` : TRAMITES_CONTROL_CLS;
}
