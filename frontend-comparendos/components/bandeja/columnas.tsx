import type { DataTableColumn } from "@flit/ui";
import { StatusBadge, TABLA_CELDA_SECUNDARIA_CLS } from "@flit/ui";
import { EstadoTexto } from "@/components/detalle/EstadoTexto";
import { Chip } from "@/components/ui/Chip";
import { URGENCIA } from "@/lib/siguientePaso";
import {
  cambioContraventor,
  consultaContraventor,
  estadoDp,
  estadoProceso,
  etapaSimit,
  fuente,
  plazoLegal,
  resultadoDp,
  ultimoHito,
  ventanaDescuento,
} from "@/lib/etiquetas";
import { formatoFecha, formatoFechaHora, formatoPesos } from "@/lib/format/date";
import type { FilaBandeja } from "@/lib/tipos";

/**
 * Columnas de la bandeja (§7.1). Las claves son las mismas del Excel (ExportacionBandeja.cs): lo visible es lo que se
 * exporta. Activo y Cobro coactivo vienen ocultas (HU #13871). Frente 7: «Estado legal» se retiró (mezclaba el plazo para
 * defenderse con el descuento); en su lugar, «Ventana de descuento», «Fin del descuento», «Plazo legal» y «Etapa en SIMIT».
 */
export const COLUMNAS_BANDEJA: DataTableColumn<FilaBandeja>[] = [
  {
    key: "numero",
    header: "Número",
    render: (f) => (
      <div className="flex flex-col">
        <span className="font-semibold">{f.numero}</span>
        {!f.esFotomulta && <span className={TABLA_CELDA_SECUNDARIA_CLS}>Comparendo físico</span>}
      </div>
    ),
  },
  { key: "placa", header: "Placa", render: (f) => f.placa ?? "—" },
  {
    key: "titular",
    header: "NIT o titular",
    render: (f) => (
      <div className="flex flex-col">
        <span>{f.titular ?? "—"}</span>
        {f.nitConsultado && <span className={TABLA_CELDA_SECUNDARIA_CLS}>{f.nitConsultado}</span>}
      </div>
    ),
  },
  {
    key: "ot",
    header: "Organismo",
    render: (f) => (
      <span title={f.secretariaTexto ?? undefined}>{f.organismo ?? (f.secretariaTexto ? <em className="text-muted-foreground">Sin mapear: {f.secretariaTexto}</em> : "—")}</span>
    ),
  },
  { key: "imposicion", header: "Imposición", render: (f) => formatoFecha(f.fechaImposicion) },
  { key: "notificacion", header: "Notificación", render: (f) => formatoFecha(f.fechaNotificacion) },
  { key: "valor", header: "Valor", align: "right", render: (f) => formatoPesos(f.valorTotal) },
  { key: "fuente", header: "Fuente", render: (f) => <Chip e={fuente(f.fuente)} /> },
  { key: "ventana", header: "Ventana de descuento", render: (f) => <Chip e={ventanaDescuento(f.ventanaDescuento)} /> },
  { key: "finDescuento", header: "Fin del descuento", render: (f) => formatoFecha(f.finDescuentoVigente) },
  {
    key: "plazoLegal",
    header: "Plazo legal",
    // Solo «Caducado el …» o «Prescrito el …»; en lo demás, «—» como las otras columnas (en celular una celda en blanco
    // se confunde con que no cargó). No dice qué hacer (eso es asesoría; espera al abogado).
    render: (f) => {
      const e = plazoLegal(f.estadoLegal, f.fechaCaducidad, f.fechaPrescripcion, formatoFecha);
      return e ? <StatusBadge label={e.texto} tone={e.tono} /> : "—";
    },
  },
  { key: "etapaSimit", header: "Etapa en SIMIT", render: (f) => (f.etapaSimit ? <Chip e={etapaSimit(f.etapaSimit)} /> : "—") },
  { key: "proceso", header: "Proceso", render: (f) => <Chip e={estadoProceso(f.estadoProceso)} /> },
  {
    key: "contraventor",
    header: "Contraventor",
    render: (f) =>
      f.contraventorNombre ? (
        <span className="inline-flex items-center gap-1.5">
          <span aria-hidden className="h-2 w-2 shrink-0 rounded-full bg-[var(--flit-success-ink)]" />
          <span>{f.contraventorNombre}</span>
          <span className="sr-only">(asignado)</span>
        </span>
      ) : (
        <Chip e={consultaContraventor(f.estadoConsultaContraventor)} />
      ),
  },
  { key: "aviso", header: "Último hito de notificación", render: (f) => <Chip e={ultimoHito(f.ultimoHito)} /> },
  { key: "cambio", header: "Cambio de contraventor", render: (f) => <Chip e={cambioContraventor(f.cambioContraventor)} /> },
  {
    key: "dp",
    header: "DP",
    render: (f) =>
      f.dpRadicado ? (
        <div className="flex flex-col gap-1">
          <span className="font-mono text-[11px]">{f.dpRadicado}</span>
          <Chip e={f.dpResultado ? resultadoDp(f.dpResultado) : estadoDp(f.dpEstado)} />
        </div>
      ) : (
        "—"
      ),
  },
  {
    key: "plazoRespuesta",
    header: "Plazo de respuesta",
    render: (f) => f.plazoRespuesta ? (
      <div className="flex min-w-[11rem] flex-col gap-1">
        <span>{formatoFecha(f.plazoRespuesta.fechaLimite)}</span>
        <span className={TABLA_CELDA_SECUNDARIA_CLS}>
          lleva {f.plazoRespuesta.diasVencidos} {f.plazoRespuesta.diasVencidos === 1 ? "día" : "días"} vencido, en días calendario desde la fecha límite
        </span>
      </div>
    ) : null,
  },
  { key: "pagado", header: "Pago", render: (f) => (f.pagado ? <StatusBadge label="Pagado" tone="success" /> : "—") },
  {
    // Frente 4: la misma acción del detalle («Qué conviene hacer»), solo el texto y su tono. Oculta por defecto; va al Excel con la clave «siguientePaso».
    key: "siguientePaso",
    header: "Siguiente paso",
    render: (f) => f.siguientePaso ? (
      <div className="flex min-w-[14rem] flex-col gap-1">
        <EstadoTexto texto={f.siguientePaso.texto} tono={URGENCIA[f.siguientePaso.urgencia].tono} />
        {f.siguientePaso.ademas && <EstadoTexto texto={f.siguientePaso.ademas} tono={URGENCIA.Revisar.tono} />}
      </div>
    ) : "—",
  },
  { key: "activo", header: "Activo", render: (f) => (f.activo ? "Sí" : "No") },
  { key: "cobroCoactivo", header: "Cobro coactivo", render: (f) => (f.enCobroCoactivo ? "Sí" : "No") },
  { key: "actividad", header: "Última actividad", render: (f) => <span className="whitespace-nowrap">{formatoFechaHora(f.ultimoEventoEn)}</span> },
];
