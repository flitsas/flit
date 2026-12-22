"use client";

import { useId, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { ETIQUETA_TIPO, MAXIMO_CAMPOS, agruparPorObjeto, camposElegibles, elegir, type CampoDetectado } from "@/lib/catalogo/campos";
import type { CampoRespuesta, VistaDatos } from "@/lib/catalogo/tipos";
import { MapeoRespuesta } from "./MapeoRespuesta";
import { WIZARD_INPUT, WIZARD_LABEL } from "./wizard-field-styles";

const CASILLA = "h-4 w-4 shrink-0 accent-[var(--di-action)]";

const OPCIONES: { valor: VistaDatos; titulo: string; ayuda: string }[] = [
  { valor: "elegidos", titulo: "Solo los datos que elijas", ayuda: "Quien consulta ve únicamente lo que tú marques." },
  { valor: "todo", titulo: "Mostrar toda la respuesta", ayuda: "Quien consulta ve todo lo que entregue el proveedor." },
];

interface Props {
  vista: VistaDatos | undefined;
  onVista: (vista: VistaDatos) => void;
  mapeo: CampoRespuesta[];
  onMapeo: (mapeo: CampoRespuesta[]) => void;
  /** Campos que trajo la prueba. Sin ellos se escriben a mano. */
  campos?: CampoDetectado[];
  error?: string;
}

/** Sección «2. Elige qué ve el usuario» del paso Mapeo. */
export function DatosVisibles({ vista, onVista, mapeo, onMapeo, campos, error }: Props) {
  const id = useId();
  const elegibles = camposElegibles(campos ?? []);

  return (
    <section aria-labelledby={`${id}-titulo`} className="flex flex-col gap-3 border-t border-[color:var(--di-border)] pt-4">
      <h3 id={`${id}-titulo`} className="text-base font-semibold text-[color:var(--di-text-primary)]">
        2. Elige qué ve el usuario
      </h3>

      <div
        role="radiogroup"
        aria-labelledby={`${id}-titulo`}
        aria-describedby={error ? `${id}-error` : undefined}
        className="grid gap-3 sm:grid-cols-2"
      >
        {OPCIONES.map((o) => (
          <label
            key={o.valor}
            className={`flex cursor-pointer items-start gap-3 rounded-[9px] border p-3 focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[var(--di-action)] ${
              vista === o.valor ? "border-[color:var(--di-action)] bg-[var(--kit-hover)]" : "border-[color:var(--di-border)]"
            }`}
          >
            <input
              type="radio"
              name={`${id}-vista`}
              aria-labelledby={`${id}-${o.valor}`}
              aria-describedby={`${id}-${o.valor}-ayuda`}
              checked={vista === o.valor}
              onChange={() => onVista(o.valor)}
              className={`mt-0.5 ${CASILLA}`}
            />
            <span className="min-w-0">
              <span id={`${id}-${o.valor}`} className="block text-sm font-semibold text-[color:var(--di-text-primary)]">
                {o.titulo}
              </span>
              <span id={`${id}-${o.valor}-ayuda`} className="block text-xs text-[color:var(--di-text-secondary)]">
                {o.ayuda}
              </span>
            </span>
          </label>
        ))}
      </div>

      {error ? (
        <p id={`${id}-error`} data-error-datos role="alert" className="text-sm font-semibold text-flit-alert">
          {error}
        </p>
      ) : null}

      {vista === "todo" ? (
        <InlineAlert tone="warning" title="Puede incluir datos personales">
          Muéstrala completa solo si quien consulta puede ver todo lo que entrega el proveedor.
        </InlineAlert>
      ) : null}

      {vista === "elegidos" ? (
        elegibles.length > 0 ? (
          <ListaDeCampos campos={elegibles} mapeo={mapeo} onMapeo={onMapeo} />
        ) : (
          <>
            <p className="text-sm text-[color:var(--di-text-secondary)]">
              Prueba el servicio para elegir los datos de una lista, o agrégalos a mano.
            </p>
            <MapeoRespuesta value={mapeo} onChange={onMapeo} />
          </>
        )
      ) : null}
    </section>
  );
}

interface ListaProps {
  campos: CampoDetectado[];
  mapeo: CampoRespuesta[];
  onMapeo: (mapeo: CampoRespuesta[]) => void;
}

/** Casillas de los datos de la prueba, agrupadas por objeto, con el nombre que verá el usuario en cada elegido. */
function ListaDeCampos({ campos, mapeo, onMapeo }: ListaProps) {
  const id = useId();
  const [busqueda, setBusqueda] = useState("");
  const texto = busqueda.trim().toLowerCase();
  const nombreDe = (ruta: string) => mapeo.find((c) => c.campoProveedor === ruta)?.campoIruc;
  const visible = (ruta: string) =>
    !texto || ruta.toLowerCase().includes(texto) || (nombreDe(ruta) ?? "").toLowerCase().includes(texto);
  const grupos = agruparPorObjeto(campos)
    .map((g) => ({ ...g, visibles: g.campos.filter((c) => visible(c.ruta)) }))
    .filter((g) => g.visibles.length > 0);
  // Datos ya guardados (o escritos a mano) que la prueba no trae: se conservan hasta que se quiten.
  const otros = mapeo.map((c, indice) => ({ ...c, indice })).filter((c) => !campos.some((k) => k.ruta === c.campoProveedor));
  const lleno = mapeo.length >= MAXIMO_CAMPOS;
  const nombres = mapeo.map((c) => c.campoIruc.trim().toLowerCase());
  const repetidos = nombres.filter((n, i) => nombres.indexOf(n) !== i);

  const quitar = (rutas: readonly string[]) => onMapeo(mapeo.filter((c) => !rutas.includes(c.campoProveedor)));

  const nombreVisible = (ruta: string, valor: string, indice: number) => {
    const malo = !valor.trim() || repetidos.includes(valor.trim().toLowerCase());
    return (
      <div className="flex flex-col gap-1 pb-2 pl-7">
        <label htmlFor={`${id}-nombre-${indice}`} className="text-xs font-semibold text-[color:var(--di-text-secondary)]">
          Nombre que verá el usuario<span className="sr-only"> para {ruta}</span>
        </label>
        <input
          id={`${id}-nombre-${indice}`}
          className={WIZARD_INPUT}
          maxLength={60}
          value={valor}
          aria-invalid={malo || undefined}
          onChange={(e) => onMapeo(mapeo.map((c, i) => (i === indice ? { ...c, campoIruc: e.target.value } : c)))}
        />
        {malo ? (
          <span className="text-xs font-medium text-flit-alert">
            {valor.trim() ? "Este nombre está repetido." : "Escribe un nombre."}
          </span>
        ) : null}
      </div>
    );
  };

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-col gap-1">
        <label htmlFor={`${id}-buscar`} className={WIZARD_LABEL}>
          Buscar dato
        </label>
        <input
          id={`${id}-buscar`}
          type="search"
          autoComplete="off"
          className={WIZARD_INPUT}
          value={busqueda}
          onChange={(e) => setBusqueda(e.target.value)}
        />
      </div>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p role="status" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
          {mapeo.length} de {MAXIMO_CAMPOS} elegidos{lleno ? ". Llegaste al máximo." : ""}
        </p>
        {mapeo.length > 0 ? (
          <Button variant="ghost" size="sm" onClick={() => onMapeo([])}>
            Quitar selección
          </Button>
        ) : null}
      </div>

      <div className="max-h-[28rem] overflow-y-auto rounded-[9px] border border-[color:var(--di-border)]">
        {grupos.map((g) => {
          // La casilla del grupo actúa sobre todos sus datos, aunque la búsqueda oculte algunos.
          const rutas = g.campos.map((c) => c.ruta);
          const marcadas = rutas.filter((r) => nombreDe(r) !== undefined).length;
          const todas = marcadas === rutas.length;
          const titulo = g.ruta.split(".").join(" › ") || "Datos generales";
          return (
            <fieldset key={g.ruta} className="min-w-0 border-b border-[color:var(--di-divider)] last:border-b-0">
              <legend className="sr-only">{titulo}</legend>
              <label className="flex min-h-11 cursor-pointer items-center gap-3 bg-[var(--di-surface-sunken)] px-3 py-2 focus-within:outline-2 focus-within:-outline-offset-2 focus-within:outline-[var(--di-action)]">
                <input
                  type="checkbox"
                  className={CASILLA}
                  aria-label={`Elegir todo el grupo ${titulo}`}
                  checked={todas}
                  ref={(el) => {
                    if (el) el.indeterminate = marcadas > 0 && !todas;
                  }}
                  disabled={!todas && mapeo.length + rutas.length - marcadas > MAXIMO_CAMPOS}
                  onChange={() => (todas ? quitar(rutas) : onMapeo(elegir(mapeo, rutas)))}
                />
                <span className="min-w-0 break-all text-sm font-semibold text-[color:var(--di-text-primary)]">{titulo}</span>
              </label>
              <ul className="grid items-start gap-x-4 px-3 sm:grid-cols-2 xl:grid-cols-3">
                {g.visibles.map((c) => {
                  const indice = mapeo.findIndex((m) => m.campoProveedor === c.ruta);
                  const marcado = indice >= 0;
                  return (
                    <li key={c.ruta}>
                      <label className="flex min-h-11 cursor-pointer items-center gap-3 py-1 focus-within:outline-2 focus-within:outline-[var(--di-action)]">
                        <input
                          type="checkbox"
                          className={CASILLA}
                          aria-label={c.ruta}
                          checked={marcado}
                          disabled={!marcado && lleno}
                          onChange={() => (marcado ? quitar([c.ruta]) : onMapeo(elegir(mapeo, [c.ruta])))}
                        />
                        <span className="min-w-0 flex-1 break-all text-sm text-[color:var(--di-text-primary)]">
                          {c.ruta.slice(c.ruta.lastIndexOf(".") + 1)}
                        </span>
                        <span className="shrink-0 text-xs text-[color:var(--di-text-tertiary)]">{ETIQUETA_TIPO[c.tipo]}</span>
                      </label>
                      {marcado ? nombreVisible(c.ruta, mapeo[indice].campoIruc, indice) : null}
                    </li>
                  );
                })}
              </ul>
            </fieldset>
          );
        })}
        {grupos.length === 0 ? (
          <p className="p-3 text-sm text-[color:var(--di-text-secondary)]">Ningún dato coincide con la búsqueda.</p>
        ) : null}
      </div>

      {otros.length > 0 ? (
        <div className="rounded-[9px] border border-[color:var(--di-border)] p-3">
          <p className={WIZARD_LABEL}>Elegidos que la prueba no trajo</p>
          <ul>
            {otros.map((c) => (
              <li key={c.indice}>
                <div className="flex flex-wrap items-center justify-between gap-2 py-1">
                  <span className="min-w-0 break-all text-sm">{c.campoProveedor || "(sin nombre)"}</span>
                  <Button variant="ghost" size="sm" aria-label={`Quitar ${c.campoProveedor}`} onClick={() => onMapeo(mapeo.filter((_, i) => i !== c.indice))}>
                    Quitar
                  </Button>
                </div>
                {nombreVisible(c.campoProveedor, c.campoIruc, c.indice)}
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </div>
  );
}
