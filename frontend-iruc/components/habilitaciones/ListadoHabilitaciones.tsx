"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import type { ActionsMenuItem } from "@flit/ui/ActionsMenu";
import { AccionesFila } from "@/components/AccionesFila";
import { ConAvisos } from "@/components/Toast";
import { ModalEcontrato } from "@/components/habilitaciones/ModalEcontrato";
import { useDescargaEcontrato } from "@/lib/habilitaciones/useDescargaEcontrato";
import { useCallback, useEffect, useMemo, useState } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { iconoComo } from "@flit/ui/iconoComo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { SelectorColumnas } from "@flit/ui/SelectorColumnas";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { usePaginacion } from "@flit/ui/usePaginacion";
import { formatearPesos, formatearNumero } from "@/lib/formato";
import { habilitaciones as repoPorDefecto, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import { ESTADO_TEXTO, type EstadoCalculado, type Habilitacion } from "@/lib/habilitaciones/tipos";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useColumnasVisibles } from "@/lib/tablas/useColumnasVisibles";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

// Columnas filtrables: el `id` une el embudo de la cabecera con su accesor.
const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "cliente", label: "Cliente", tipo: "texto" },
  { id: "servicio", label: "Servicio", tipo: "texto" },
  {
    id: "estado",
    label: "Estado",
    tipo: "seleccion",
    opciones: (Object.keys(ESTADO_TEXTO) as EstadoCalculado[]).map((e) => ({ value: e, label: ESTADO_TEXTO[e] })),
  },
  {
    id: "econtrato",
    label: "Econtrato",
    tipo: "seleccion",
    opciones: ["Con econtrato", "Sin econtrato"].map((v) => ({ value: v, label: v })),
  },
];
const textoEcontrato = (h: Habilitacion) => (h.tieneEcontrato ? "Con econtrato" : "Sin econtrato");
const ACCESORES = {
  columnas: {
    cliente: (h: Habilitacion) => h.cliente,
    servicio: (h: Habilitacion) => h.servicioNombre,
    estado: (h: Habilitacion) => h.estado,
    econtrato: textoEcontrato,
  },
  busqueda: (h: Habilitacion) => [h.cliente, h.servicioNombre],
};

/** Columnas que se pueden ocultar; «Acciones» es fija. Orden de la tabla. */
const OPCIONES_COLUMNAS = [
  { clave: "cliente", texto: "Cliente" },
  { clave: "servicio", texto: "Servicio" },
  { clave: "estado", texto: "Estado" },
  { clave: "cupo", texto: "Cupo" },
  { clave: "valor", texto: "Precio y valor" },
  { clave: "vigencia", texto: "Vence" },
  { clave: "econtrato", texto: "Econtrato" },
];
const CLAVES_COLUMNAS = OPCIONES_COLUMNAS.map((c) => c.clave);

const TONO: Record<EstadoCalculado, StatusTone> = {
  Activa: "success",
  PorAgotarse: "warning",
  Agotada: "danger",
  Pausada: "neutral",
  Vencida: "neutral",
};

/** Explica cada estado en una frase, para que el administrador sepa qué pasa con el cliente. */
const EXPLICACION: Record<EstadoCalculado, string> = {
  Activa: "El cliente puede consultar.",
  PorAgotarse: "Ya usó el 80 % o más del cupo.",
  Agotada: "Llegó al cupo: el cliente no puede consultar. Recarga para reactivarlo.",
  Pausada: "Pausada a mano: el cliente no puede consultar.",
  Vencida: "Terminó el periodo: no puede consultar.",
};

function fechaCorta(iso: string): string {
  const [a, m, d] = iso.slice(0, 10).split("-");
  return a && m && d ? `${d}/${m}/${a}` : iso;
}

/** Cupo en una celda: cuántas consultas incluye, cuántas usó, cuántas le quedan y qué porcentaje lleva. */
function CeldaCupo({ h }: { h: Habilitacion }) {
  const agotada = h.restante <= 0;
  const tono = agotada ? "bg-[color:var(--di-danger)]" : h.porcentaje >= 80 ? "bg-[color:var(--di-warning)]" : "bg-[color:var(--di-success)]";
  return (
    <div className="flex min-w-[12rem] flex-col gap-1.5">
      <dl className="grid grid-cols-3 gap-2 text-xs">
        <div>
          <dt className="text-[color:var(--di-text-tertiary)]">Incluidas</dt>
          <dd className="text-sm font-semibold">{formatearNumero(h.cupoTotal)}</dd>
        </div>
        <div>
          <dt className="text-[color:var(--di-text-tertiary)]">Usadas</dt>
          <dd className="text-sm font-semibold">{formatearNumero(h.consumido)}</dd>
        </div>
        <div>
          <dt className="text-[color:var(--di-text-tertiary)]">Disponibles</dt>
          <dd className={`text-sm font-semibold ${agotada ? "text-flit-alert" : ""}`}>{formatearNumero(h.restante)}</dd>
        </div>
      </dl>
      <div
        role="progressbar"
        aria-label={`Cupo usado de ${h.cliente}: ${h.porcentaje} %`}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={Math.min(100, h.porcentaje)}
        className="h-2 w-full overflow-hidden rounded-full bg-[color:var(--di-surface-sunken)]"
      >
        <div className={`h-full rounded-full ${tono}`} style={{ width: `${Math.min(100, h.porcentaje)}%` }} />
      </div>
      <span className="text-xs text-[color:var(--di-text-tertiary)]">{h.porcentaje} % usado</span>
    </div>
  );
}

/** Lista de habilitaciones por cliente con su estado calculado, cupo y acciones (solo Super Admin). */
export function ListadoHabilitaciones({ repo = repoPorDefecto }: { repo?: HabilitacionesRepositorio }) {
  return (
    <ConAvisos>
      <Listado repo={repo} />
    </ConAvisos>
  );
}

function Listado({ repo }: { repo: HabilitacionesRepositorio }) {
  const [conEcontrato, setConEcontrato] = useState<Habilitacion | null>(null);
  const { descargando, descargar } = useDescargaEcontrato(repo);
  const router = useRouter();
  const [filas, setFilas] = useState<Habilitacion[]>([]);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [intento, setIntento] = useState(0);
  const [clienteFiltro, setClienteFiltro] = useState("");
  const [aviso, setAviso] = useState<{ tono: "success" | "error"; texto: string } | null>(null);
  const [ocupado, setOcupado] = useState<string | null>(null);
  const pg = usePaginacion("iruc.habilitaciones");
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO, onCambio: () => pg.setPage(1) });

  useEffect(() => {
    let vigente = true;
    repo
      .listar()
      .then((r) => {
        if (!vigente) return;
        setFilas(r);
        setStatus("ready");
      })
      .catch(() => vigente && setStatus("error"));
    return () => {
      vigente = false;
    };
  }, [repo, intento]);

  const reintentar = useCallback(() => {
    setStatus("loading");
    setIntento((n) => n + 1);
  }, []);

  const clientes = useMemo(() => {
    const unicos = new Map<string, string>();
    filas.forEach((f) => unicos.set(f.tenantId, f.cliente));
    return [...unicos].map(([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label, "es"));
  }, [filas]);

  const porCliente = useMemo(() => (clienteFiltro ? filas.filter((f) => f.tenantId === clienteFiltro) : filas), [filas, clienteFiltro]);
  const visibles = useMemo(() => filtrarFilas(porCliente, filtros.condiciones, filtros.busqueda, ACCESORES), [porCliente, filtros.condiciones, filtros.busqueda]);

  const alternarPausa = async (h: Habilitacion) => {
    const nuevo = h.estado === "Pausada" ? "Activa" : "Pausada";
    setOcupado(h.id);
    setAviso(null);
    try {
      await repo.cambiarEstado(h.id, nuevo);
      setFilas((prev) => prev.map((f) => (f.id === h.id ? { ...f, estado: nuevo === "Pausada" ? "Pausada" : "Activa" } : f)));
      setAviso({ tono: "success", texto: nuevo === "Pausada" ? `Pausaste «${h.servicioNombre}» para ${h.cliente}.` : `Activaste «${h.servicioNombre}» para ${h.cliente}.` });
      setIntento((n) => n + 1);
    } catch {
      setAviso({ tono: "error", texto: "No se pudo cambiar el estado. Intenta de nuevo." });
    } finally {
      setOcupado(null);
    }
  };

  const columnasVisibles = useColumnasVisibles("habilitaciones", CLAVES_COLUMNAS, undefined, (ocultas) => ocultas.forEach((c) => filtros.quitarColumna(c)));
  const columnasTabla: DataTableColumn<Habilitacion>[] = [
    { key: "cliente", header: encabezadoFiltrable(COLUMNAS_FILTRO, "cliente", filtros), render: (h) => <span className="font-semibold">{h.cliente}</span> },
    { key: "servicio", header: encabezadoFiltrable(COLUMNAS_FILTRO, "servicio", filtros), render: (h) => h.servicioNombre },
    {
      key: "estado",
      header: encabezadoFiltrable(COLUMNAS_FILTRO, "estado", filtros),
      render: (h) => (
        <div className="flex min-w-0 flex-col gap-1">
          <StatusBadge label={ESTADO_TEXTO[h.estado]} tone={TONO[h.estado]} />
          <span className="text-xs text-[color:var(--di-text-tertiary)]">{EXPLICACION[h.estado]}</span>
        </div>
      ),
    },
    {
      key: "cupo",
      header: "Cupo",
      render: (h) => <CeldaCupo h={h} />,
    },
    {
      key: "valor",
      header: "Precio y valor",
      render: (h) => (
        <div className="flex min-w-0 flex-col gap-0.5 text-sm">
          <span>
            <span className="font-semibold">{formatearPesos(h.precio)}</span> por consulta
          </span>
          <span className="text-xs text-[color:var(--di-text-tertiary)]">Valor del cupo: {formatearPesos(h.cupoTotal * h.precio)}</span>
        </div>
      ),
    },
    {
      key: "vigencia",
      header: "Vence",
      render: (h) => (
        <div className="flex min-w-0 flex-col gap-0.5 text-sm">
          <span className="font-semibold">{h.fin ? fechaCorta(h.fin) : "No vence"}</span>
          <span className="text-xs text-[color:var(--di-text-tertiary)]">{h.fin ? "Fin de la vigencia" : `Desde ${fechaCorta(h.inicio)}`}</span>
        </div>
      ),
    },
    {
      key: "econtrato",
      header: encabezadoFiltrable(COLUMNAS_FILTRO, "econtrato", filtros),
      render: (h) => (
        <div className="flex min-w-0 flex-col items-start gap-1">
          <StatusBadge label={textoEcontrato(h)} tone={h.tieneEcontrato ? "success" : "neutral"} />
          {h.tieneEcontrato && h.econtratoNombre ? <span className="break-all text-xs text-[color:var(--di-text-tertiary)]">{h.econtratoNombre}</span> : null}
        </div>
      ),
    },
    {
      key: "acciones",
      header: "Acciones",
      render: (h) => {
        const items: ActionsMenuItem[] = [{ key: "recargar", label: "Recargar cupo", icon: iconoComo("pesos"), onSelect: () => router.push(`/habilitaciones/${encodeURIComponent(h.id)}/recargar`) }];
        items.push({
          key: "econtrato",
          label: h.tieneEcontrato ? "Reemplazar econtrato" : "Agregar econtrato",
          icon: iconoComo("archivo-subir"),
          onSelect: () => setConEcontrato(h),
        });
        if (h.tieneEcontrato) {
          items.push({
            key: "descargar",
            label: "Descargar econtrato",
            icon: iconoComo("nube-bajar"),
            disabled: descargando === h.id,
            onSelect: () => void descargar(h.id, h.econtratoNombre ?? "econtrato.pdf"),
          });
        }
        if (h.estado !== "Vencida" && h.estado !== "Agotada") {
          items.push({
            key: "pausa",
            label: h.estado === "Pausada" ? "Activar" : "Pausar",
            icon: iconoComo(h.estado === "Pausada" ? "encendido" : "pausa"),
            tone: h.estado === "Pausada" ? "default" : "danger",
            disabled: ocupado === h.id,
            onSelect: () => void alternarPausa(h),
          });
        }
        return <AccionesFila ariaLabel={`Acciones para ${h.cliente} · ${h.servicioNombre}`} items={items} />;
      },
    },
  ];

  const columnas = columnasTabla.filter((c) => c.key === "acciones" || columnasVisibles.esVisible(c.key));

  return (
    <section aria-labelledby="titulo-habilitaciones" className="flex min-w-0 flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-habilitaciones"
        aria-labelledby="titulo-habilitaciones"
        titulo="Clientes habilitados"
        descripcion="Qué servicios puede consultar cada cliente, cuánto cupo le queda y su estado"
        icono="empresas"
      />

      <div className="flex flex-wrap items-end justify-between gap-3">
        <div className="w-full max-w-sm">
          <SearchableSelect label="Cliente" options={clientes} value={clienteFiltro} defaultLabel="Todos los clientes" onChange={(v) => { setClienteFiltro(v); pg.setPage(1); }} />
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <SelectorColumnas columnas={OPCIONES_COLUMNAS} visibles={columnasVisibles.visibles} onCambio={columnasVisibles.setVisibles} contador />
          <Link
            href="/habilitaciones/nueva"
            className="rounded-[9px] bg-[color:var(--di-action)] px-4 py-2 text-sm font-semibold text-[color:var(--di-on-action)] hover:opacity-90"
          >
            Habilitar servicio a un cliente
          </Link>
        </div>
      </div>

      {aviso ? (
        <InlineAlert tone={aviso.tono === "success" ? "success" : "error"}>{aviso.texto}</InlineAlert>
      ) : null}

      {descargando ? <VehicleLoader label="Descargando el econtrato…" /> : null}

      <UiStateBoundary status={status} errorMessage="No se pudieron cargar los clientes habilitados." onRetry={reintentar}>
        {visibles.length === 0 ? (
          <EstadoVacio
            titulo="Aún no hay clientes habilitados"
            mensaje={clienteFiltro ? "Este cliente no tiene servicios habilitados." : "Habilita un servicio a un cliente para que pueda consultarlo."}
            acciones={[
              <Link key="nueva" href="/habilitaciones/nueva" className="rounded-[9px] bg-[color:var(--di-action)] px-4 py-2 text-sm font-semibold text-[color:var(--di-on-action)]">
                Habilitar servicio
              </Link>,
            ]}
          />
        ) : (
          <DataTable
            ariaLabel="Clientes habilitados"
            columns={columnas}
            rows={pg.paginar(visibles)}
            getRowKey={(h) => h.id}
            pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: visibles.length, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
          />
        )}
      </UiStateBoundary>

      {conEcontrato ? (
        <ModalEcontrato
          habilitacion={conEcontrato}
          repo={repo}
          onCerrar={() => setConEcontrato(null)}
          onCargado={(actualizada) => {
            setFilas((prev) => prev.map((f) => (f.id === actualizada.id ? actualizada : f)));
            setConEcontrato(null);
          }}
        />
      ) : null}
    </section>
  );
}
