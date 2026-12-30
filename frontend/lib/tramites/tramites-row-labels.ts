/**
 * Rótulos de una fila del listado de trámites, en TEXTO PLANO.
 *
 * Viven aquí y no dentro de `TramitesTable` porque los usan DOS consumidores: la celda que se pinta
 * en pantalla y la columna que se escribe en el Excel (ver `exportFields` en
 * `tramites-table-columns.ts`). Con una copia en cada sitio, el día que cambie el rótulo de una
 * fuente o el respaldo del nombre de un paso, la tabla y el archivo exportado dirían cosas
 * distintas sobre el mismo trámite — y el archivo es justo lo que se reenvía por correo a quien no
 * puede contrastarlo con la pantalla.
 *
 * Todo lo de aquí es PURO: recibe la fila y devuelve texto (o un color de marca). Nada de JSX, para
 * que el módulo de columnas pueda importarlo sin arrastrar el componente.
 */

import type {
  FirmaParteEstado,
  InstanceSummary,
  RuntConfirmedValue,
  TramiteCanal,
  TramiteFuente,
} from '@/lib/api/types/procedure-runtime';
import { digitoEsPrimerNumero } from '@/lib/tramites/plate-format';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';

export function vehiculo(item: InstanceSummary): string {
  const text = `${item.vehiculoMarca ?? ''} ${item.vehiculoLinea ?? ''}`.trim();
  return text || '—';
}

const MODALIDAD_SHORT: Record<ProcedureFamily, string> = {
  OTROS: 'Otros',
  MATRICULAS: 'Matrícula',
  TRASPASO: 'Traspaso',
};

/**
 * Qué rotula la fila del listado: el nombre del TIPO, no el de su familia.
 *
 * <p>HU #12181 — antes el tipo solo mandaba en OTROS, y en las otras dos familias se rotulaba
 * «Matrícula» o «Traspaso». Pero la familia tampoco identifica ahí: `TRASPASO_STANDARD` y
 * `TRASPASO_UNILATERAL` son trámites distintos —en el unilateral el comprador ni siquiera
 * comparece— y los dos se leían «Traspaso». El nombre del tipo es lo que el gestor reconoce, en
 * las tres familias.</p>
 *
 * <p>Respaldo a la familia si el tipo no está parametrizado o el expediente viene de un backend
 * anterior al campo: la celda nunca queda vacía, y una fila sin tipo se sigue pintando.</p>
 */
export function tramiteLabel(item: InstanceSummary): string {
  return item.tipoNombre?.trim() || MODALIDAD_SHORT[item.modalidad] || '—';
}

/**
 * HU #12183 — las marcas informativas de la fila, en el orden en que se pintan.
 *
 * <p>Prenda, transformación y múltiples propietarios (ADR-0053). El borrador del requerimiento
 * pedía «un ícono por tipo de trámite», que serían quince y ninguno diría nada que la columna
 * «Trámite» no diga ya con palabras. Estas marcan lo que NO se ve en ninguna otra columna.</p>
 *
 * <p>El rótulo no es decorativo: los íconos son círculos de color —verde, azul y turquesa— y el color no
 * puede ser el único portador del significado. Va como `alt` de la imagen, así que un lector de
 * pantalla lee «Con prenda» y quien pasa el ratón ve el mismo texto.</p>
 *
 * <p>Los SVG traen su propio círculo de color: se pintan enteros, sin pastilla ni recoloreado por
 * CSS, igual que los íconos de estado.</p>
 */
export const MARCAS_TRAMITE = [
  {
    id: 'prenda',
    label: 'Con prenda',
    src: '/assets/kit/tramite-prenda.svg',
    lee: (item: InstanceSummary) => item.tienePrenda === true,
  },
  {
    id: 'transformacion',
    label: 'Con transformación',
    src: '/assets/kit/tramite-transformacion.svg',
    lee: (item: InstanceSummary) => item.tieneTransformacion === true,
  },
  {
    // ADR-0053 — algún lado tiene 2+ propietarios. Como las otras dos, marca algo que la fila no
    // dice por sí sola: sin ella, un copropietario pasa desapercibido entre los nombres de la celda.
    id: 'multiples-propietarios',
    label: 'Con múltiples propietarios',
    src: '/assets/marcas/multiples-propietarios.svg',
    lee: (item: InstanceSummary) => item.multiplesPropietarios === true,
  },
] as const;

/** Marcas activas de una fila, en orden. Vacío si no tiene ninguna. */
export function marcasDe(item: InstanceSummary): readonly (typeof MARCAS_TRAMITE)[number][] {
  return MARCAS_TRAMITE.filter((marca) => marca.lee(item));
}

/**
 * Las marcas en TEXTO, para el Excel. Un archivo no puede llevar el ícono, y sin esta columna el
 * dato desaparecería justo en el sitio donde nadie puede contrastarlo con la pantalla.
 */
export function marcasLabel(item: InstanceSummary): string {
  const partes = marcasDe(item).map((m) => m.label.replace('Con ', '') as string);
  const quipux = quipuxMarca(item);
  if (quipux) partes.push(quipux.texto);
  return partes.join(', ');
}

export type QuipuxEstado = NonNullable<InstanceSummary["quipuxEstado"]>;

/**
 * Etiqueta «QX · …» de la columna Marcas: en qué punto del canal Quipux está el trámite. Solo los
 * estados que NO dice ya el estado del trámite: aprobado y rechazado no se pintan (ni van al Excel).
 * Discreta a propósito: etiqueta plana pequeña, y solo «Falló» lleva tono de alerta.
 */
export const QUIPUX_MARCA: Partial<
  Record<QuipuxEstado, { texto: string; ayuda: string; tono: "danger" | "info" | "neutral" }>
> = {
  en_cola: {
    texto: "QX · En cola",
    ayuda: "Se radica automáticamente en Quipux; el estado cambia cuando Quipux lo confirme.",
    tono: "neutral",
  },
  radicado: {
    texto: "QX · Radicado",
    ayuda: "Radicado en Quipux; esperando la decisión del organismo.",
    tono: "info",
  },
  fallido: {
    texto: "QX · Falló",
    ayuda: "Quipux no respondió tras varios intentos. Revisa el LOG QX y reintenta desde la consola de Quipux.",
    tono: "danger",
  },
};

/** Datos de la píldora Quipux de la fila, o null si no va por Quipux (o estado desconocido). */
export function quipuxMarca(item: InstanceSummary): NonNullable<(typeof QUIPUX_MARCA)[QuipuxEstado]> | null {
  const estado = item.quipuxEstado;
  return estado ? (QUIPUX_MARCA[estado] ?? null) : null;
}

/**
 * Nombres de paso por familia — RESPALDO para expedientes servidos por un backend anterior a
 * `pasoNombre`. No se amplía: desde ADR-0050 el recorrido lo define el TIPO, no la familia, así que
 * una lista por familia no puede acertar en OTROS —quince tipos con recorridos distintos— y de hecho
 * estaba VACÍA, que es por lo que esas filas mostraban «—».
 */
const STEP_LABELS_FALLBACK: Record<ProcedureFamily, string[]> = {
  OTROS: [],
  MATRICULAS: [
    'Consulta VIN',
    'Datos y Documentos del Trámite',
    'Comprador',
    'Identidad',
    'Resumen del trámite',
  ],
  TRASPASO: [
    'Consulta del vehículo',
    'Datos y Documentos del Trámite',
    'Vendedor',
    'Comprador',
    'Datos comerciales',
    'Resumen del trámite',
  ],
};

/** Rótulo del paso en curso: manda el que arma el recorrido del tipo en el servidor. */
export function stepLabel(item: InstanceSummary): string {
  return (
    item.pasoNombre?.trim() ||
    STEP_LABELS_FALLBACK[item.modalidad]?.[item.pasoActual - 1] ||
    '—'
  );
}

/**
 * Acreditación de una parte (identidad validada o firma del baúl) en la columna "Firmas".
 *
 * El diseño la dibuja como TEXTO PLANO de color, no como píldora, así que aquí solo se necesita
 * etiqueta + color, y se usan los tonos EXACTOS de la propuesta por decisión expresa del usuario.
 *
 * DEUDA DE CONTRASTE CONOCIDA: sobre blanco, `#F9AC00` da 1.9:1 y `#16A34A` 3.3:1, por debajo del
 * 4.5:1 que pide AA para texto. Se asume a sabiendas: el estado nunca depende solo del color —la
 * etiqueta lo dice— pero la legibilidad sigue siendo peor de lo que exige la norma. Se documentó
 * junto a las otras dos deudas de contraste abiertas (blanco sobre `#8CC63F` y sobre `#FF4E00`).
 */
export const FIRMA_TEXTO: Record<FirmaParteEstado, { label: string; color: string }> = {
  firmado: { label: 'Firmado', color: 'var(--flit-success-ink)' },
  pendiente: { label: 'Sin firma', color: 'var(--badge-warning-fg)' },
  // La propuesta no dibuja una firma rechazada, así que no hay "tono exacto" que copiar: se queda
  // el naranja de marca en su variante para texto, que sí cumple contraste.
  rechazado: { label: 'Rechazado', color: 'var(--destructive)' },
};

export const IDENTIDAD_VENCIDA_LABEL = 'Identidad vencida';

/** Bug #15279 — ¿la identidad vencida es la de ESTA parte? La marca de la fila no dice de cuál. */
export function parteConIdentidadVencida(
  item: { partesIdentidadVencida?: string[] },
  parte: 'comprador' | 'vendedor',
): boolean {
  return item.partesIdentidadVencida?.some((p) => p.toLowerCase() === parte) ?? false;
}

/**
 * Bug #15279 — texto y color de la firma de una parte. Si está pendiente porque la identidad venció se
 * dice «Identidad vencida»: «Sin firma» no le indica al gestor que tiene que reenviar la validación.
 */
export function firmaTexto(estado: FirmaParteEstado, identidadVencida?: boolean): { label: string; color: string } {
  return estado === 'pendiente' && identidadVencida
    ? { label: IDENTIDAD_VENCIDA_LABEL, color: FIRMA_TEXTO.pendiente.color }
    : FIRMA_TEXTO[estado];
}

/** HU #11057 — etiqueta de la columna Fuente. No hay "QX": Quipux es canal de salida, no de entrada. */
export const FUENTE_LABEL: Record<TramiteFuente, string> = {
  dashboard: 'Dashboard',
  integracion: 'Integración',
  migrado: 'Migrado',
};

/**
 * Épica #14296 (HUs #14321/#14322) — ÚNICA fuente de los nombres de canal en el frontend. Los códigos
 * son los del contrato (`TramiteCanal` en el backend / enum del OpenAPI). Ningún otro archivo escribe
 * estos textos.
 */
export const CANAL_LABEL: Record<TramiteCanal, string> = {
  tramites: 'Trámites',
  pn_web: 'Persona Natural Web',
  pn_punto: 'Persona Natural OT',
  integracion: 'Integración',
  aplicacion: 'Aplicación',
};

/** Canales en el orden en que se ofrecen en los selectores. */
export const CANALES_ORDENADOS: readonly TramiteCanal[] = [
  'tramites',
  'pn_web',
  'pn_punto',
  'integracion',
  'aplicacion',
];

/** Canal que se muestra cuando el backend no lo trae (histórico o backend anterior). */
export const CANAL_POR_DEFECTO: TramiteCanal = 'tramites';

/** Nombre del canal; un código desconocido (contrato nuevo) se muestra tal cual, sin inventar. */
export function canalLabel(canal: string | null | undefined): string {
  if (!canal) return CANAL_LABEL[CANAL_POR_DEFECTO];
  return CANAL_LABEL[canal as TramiteCanal] ?? canal;
}

/**
 * Feature #12276 (HU #12312) — texto de la columna «Confirmado en RUNT»: SÍ, NO o vacío (la celda
 * pinta «—», el Excel deja la celda vacía). Sin explicaciones: el porqué vive en el Historial de
 * plataforma, no en el listado del gestor.
 */
export const RUNT_CONFIRMED_LABEL: Record<RuntConfirmedValue, string> = {
  yes: 'SÍ',
  no: 'NO',
  not_consulted: '',
};

export function runtConfirmadoLabel(item: InstanceSummary): string {
  return item.runtConfirmed ? RUNT_CONFIRMED_LABEL[item.runtConfirmed] : '';
}

/** Datos mínimos para leer el dígito de placa; los comparten el listado del gestor y la bandeja del OT. */
export interface DigitoPlacaDatos {
  digito?: string | null;
  declarado?: boolean | null;
  clase?: string | null;
  rutaCorta?: boolean | null;
}

/**
 * Epic #14503 (HU #14744) — texto de la columna «Dígito de placa» (celda y Excel). Ruta corta (placa
 * del RUNT) y no decidido → «—»; con dígito → «Inicia en N» (moto y motocarro) o «Termina en N»;
 * declarado sin dígito → «Sin preferencia».
 */
export function digitoPlacaLabel(d: DigitoPlacaDatos): string {
  if (d.rutaCorta === true) return '—';
  const digito = d.digito?.trim();
  if (digito) return `${digitoEsPrimerNumero(d.clase) ? 'Inicia' : 'Termina'} en ${digito}`;
  return d.declarado === true ? 'Sin preferencia' : '—';
}

export function digitoPlacaLabelDeFila(item: InstanceSummary): string {
  // En «Todos» las filas que no son matrícula quedan vacías (no «—», que significa ruta corta).
  if (item.modalidad !== 'MATRICULAS') return '';
  return digitoPlacaLabel({
    digito: item.plateDigitoPreferido,
    declarado: item.plateDigitoDeclarado,
    clase: item.clase,
    rutaCorta: item.placaRutaCorta,
  });
}
