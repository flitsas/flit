"use client";

import { useEffect, useRef, useState } from "react";
import { SearchableSelect } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { ChipFiltro, EMBUDO_CLS } from "@flit/ui/ChipsFiltro";
import { rutaKit } from "@flit/ui/iconos-mapas";
import { controlCls, ETIQUETA_CLS, FECHA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { apiFetch } from "@/lib/api";
import type { ResumenCartas } from "@/lib/cartasDp";
import { cuentaDeTarjeta, elegirTarjeta, hayFiltros, LISTA_POR_DEFECTO, opcionesEstadoCarta, tarjetaActiva, TARJETAS_CARTAS, type EstadoListaCartas, type TarjetaCartas } from "@/lib/cartasVista";
import type { Organismo, Pagina } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";
import { textoCartas } from "@/lib/armarCarta";

const DISCO: Record<TarjetaCartas, string> = {
  porRadicar: rutaKit("estado-preparado"),
  envioFallido: rutaKit("estado-rechazado"),
  porConfirmar: rutaKit("estado-entregado"),
  vencidas: rutaKit("estado-pendiente"),
  enCurso: rutaKit("estado-revocado"),
};

/** Lo que pide atención hoy. Clic filtra; segundo clic suelta. Sin conteo todavía, un guion: un 0 diría que no hay. */
export function TarjetasCartas({ resumen, estado, onCambio }: { resumen: ResumenCartas | null; estado: EstadoListaCartas; onCambio: (e: EstadoListaCartas) => void }) {
  const activa = tarjetaActiva(estado);
  return (
    <div role="group" aria-label="Cartas que piden atención" className={EMBUDO_CLS}>
      {TARJETAS_CARTAS.map((t) => {
        const n = cuentaDeTarjeta(resumen, t.id);
        return (
          <ChipFiltro
            key={t.id}
            activo={activa === t.id}
            aria-label={n === null ? t.texto : `${t.texto}: ${textoCartas(n)}`}
            onClick={() => onCambio(elegirTarjeta(estado, t.id))}
            cifra={n === null ? "—" : n.toLocaleString("es-CO")}
            // En celular la etiqueta más larga ocupa tres líneas: todas las reservan y las cifras quedan alineadas.
            etiqueta={<span className="block max-sm:min-h-12">{t.texto}</span>}
            icono={DISCO[t.id]}
          />
        );
      })}
    </div>
  );
}

const POR_PEDIDO = 200;

/** Todos los organismos: el catálogo cabe en dos pedidos y el buscador filtra sin volver a preguntar. */
async function todosLosOrganismos(signal: AbortSignal): Promise<Organismo[]> {
  const pedir = (pagina: number) => apiFetch<Pagina<Organismo>>("/organismos", { signal, query: { pagina, tamano: POR_PEDIDO } });
  const primera = await pedir(1);
  const faltan = Math.ceil(primera.total / POR_PEDIDO) - 1;
  const demas = await Promise.all(Array.from({ length: Math.max(0, faltan) }, (_, i) => pedir(i + 2)));
  return [primera, ...demas].flatMap((p) => p.items);
}

/** La fila de filtros de la bandeja de cartas. */
export function FiltrosDeCartas({ estado, onCambio }: { estado: EstadoListaCartas; onCambio: (e: EstadoListaCartas) => void }) {
  const cambiar = (c: Partial<EstadoListaCartas>) => onCambio({ ...estado, ...c, pagina: 1 });
  // Lo que se escribe se aplica al dejar de escribir, como en la bandeja de comparendos.
  const [texto, setTexto] = useState(estado.buscar);
  const [aplicado, setAplicado] = useState(estado.buscar);
  if (estado.buscar !== aplicado) {
    // Cambió por fuera de la caja («Ver todas las cartas»): la caja dice lo mismo que el filtro.
    setAplicado(estado.buscar);
    setTexto(estado.buscar);
  }
  const espera = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  // La espera termina después de otros cambios: aplica sobre los filtros de ese momento, no sobre los de cuando se escribió.
  const alAplicar = useRef(cambiar);
  useEffect(() => {
    alAplicar.current = cambiar;
  });
  useEffect(() => () => clearTimeout(espera.current), []);
  // El catálogo se pide al llegar al filtro, o de una vez si ya viene elegido (hace falta su nombre).
  const [pedirOrganismos, setPedirOrganismos] = useState(!!estado.organismo);
  const organismos = useCarga(pedirOrganismos ? "cartas:organismos" : null, todosLosOrganismos);
  const cargando = organismos.estado === "loading";
  // En celular solo queda a la vista la búsqueda: los demás filtros empujaban la lista fuera de la pantalla.
  const [masFiltros, setMasFiltros] = useState(false);
  const puestos = [estado.estado, estado.organismo, estado.desde, estado.hasta].filter(Boolean).length;
  const secundario = masFiltros ? "" : "max-sm:hidden";

  return (
    <div className="grid grid-cols-1 items-end gap-3 sm:grid-cols-2 xl:grid-cols-[2fr_1fr_2fr_1fr_1fr_auto]">
      <label className={ETIQUETA_CLS}>
        Buscar
        <input
          type="search"
          className={INPUT_CLS}
          value={texto}
          placeholder="Radicado, comparendo o placa"
          maxLength={60}
          onChange={(e) => {
            const valor = e.target.value;
            setTexto(valor);
            clearTimeout(espera.current);
            espera.current = setTimeout(() => alAplicar.current({ buscar: valor }), 400);
          }}
        />
      </label>
      <button type="button" className={`${controlCls(puestos > 0)} justify-self-start sm:hidden`} aria-expanded={masFiltros} onClick={() => setMasFiltros((v) => !v)}>
        <Icono nombre="filtro" className="h-3.5 w-3.5" />
        {masFiltros ? "Menos filtros" : puestos > 0 ? `Más filtros (${puestos})` : "Más filtros"}
      </button>
      <label className={`${ETIQUETA_CLS} ${secundario}`}>
        Estado
        <select className={INPUT_CLS} value={estado.estado} onChange={(e) => cambiar({ estado: e.target.value, vencidas: false, porConfirmar: false })}>
          <option value="">Todos</option>
          {opcionesEstadoCarta(estado.estado).map((o) => (
            <option key={o.valor} value={o.valor}>
              {o.texto}
            </option>
          ))}
        </select>
      </label>
      <div className={`${ETIQUETA_CLS} ${secundario}`} onFocusCapture={() => setPedirOrganismos(true)}>
        <span aria-hidden="true">Organismo de tránsito</span>
        <SearchableSelect
          hideLabel
          label="Organismo de tránsito"
          defaultLabel="Todos"
          placeholder={cargando ? "Cargando…" : "Todos"}
          noResultsLabel={organismos.estado === "error" ? "No se pudieron cargar los organismos" : cargando ? "Cargando organismos…" : "Ningún organismo coincide"}
          options={(organismos.datos ?? []).map((o) => ({ value: o.id, label: o.nombre, hint: o.codigo }))}
          value={estado.organismo}
          onChange={(organismo) => cambiar({ organismo })}
          className="[&_input]:rounded-[9px] [&_input]:bg-card [&_input]:font-normal [&_input]:text-foreground sm:[&_input]:text-sm"
        />
      </div>
      <label className={`${ETIQUETA_CLS} ${secundario}`}>
        Enviada desde
        <input type="date" className={FECHA_CLS} value={estado.desde} max={estado.hasta || undefined} onChange={(e) => cambiar({ desde: e.target.value })} />
      </label>
      <label className={`${ETIQUETA_CLS} ${secundario}`}>
        Enviada hasta
        <input type="date" className={FECHA_CLS} value={estado.hasta} min={estado.desde || undefined} onChange={(e) => cambiar({ hasta: e.target.value })} />
      </label>
      <button
        type="button"
        className="min-h-10 justify-self-start max-sm:disabled:hidden text-sm font-semibold text-flit-brand-ink hover:underline focus-visible:outline-2 disabled:cursor-default disabled:text-muted-foreground disabled:no-underline disabled:opacity-60"
        disabled={!hayFiltros(estado) && !texto}
        onClick={() => {
          clearTimeout(espera.current);
          setTexto("");
          onCambio({ ...LISTA_POR_DEFECTO, empresa: estado.empresa, tamano: estado.tamano });
        }}
      >
        Quitar filtros
      </button>
    </div>
  );
}
