"use client";

import { useEffect, useId, useState, type ReactNode } from "react";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Modal } from "@flit/ui/Modal";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { AYUDA_CLS, CAMPO_CLS, ETIQUETA_CLS } from "@/components/comun/estilos";
import { mensajeErrorFijo } from "@/lib/errores";
import { obtenerRunt } from "@/lib/flota/api";
import type { RespuestaRunt } from "@/lib/flota/tipos";

export const TEXTO_RUNT_NO_DISPONIBLE = "La respuesta completa del RUNT no está disponible para esta ejecución";
export const AVISO_LEY_1581_RUNT =
  "Esta respuesta contiene datos personales (documentos y nombres) protegidos por la Ley 1581 de 2012. Úsalos solo para la finalidad autorizada. Cada lectura queda registrada con tu usuario.";

type Carga = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; secciones: Array<[string, unknown]> | null };

/** Títulos de RuntCompleto.secciones (1.4.0). Una clave desconocida se muestra tal cual. */
const TITULOS_SECCION: Readonly<Record<string, string>> = {
  informacionGeneral: "Información general",
  datosTecnicos: "Datos técnicos",
  soat: "SOAT",
  rtm: "RTM",
  propietarios: "Propietarios",
  gravamenes: "Gravámenes",
  limitaciones: "Limitaciones",
};

/** Secciones del cuerpo: `secciones` (C7) o, en la forma anterior, las claves del `cuerpo`. null = sin cuerpo (C7). */
function seccionesDe(r: RespuestaRunt): Array<[string, unknown]> | null {
  if (r.disponible === false) return null;
  const fuente = r.secciones ?? r.cuerpo;
  // El marcador «cuerpo_no_disponible» (C7) llega como texto: no es un objeto y cae aquí.
  if (!fuente || typeof fuente !== "object") return null;
  const entradas = Array.isArray(fuente)
    ? fuente.map((v, i) => [`Sección ${i + 1}`, v] as [string, unknown])
    : Object.entries(fuente as Record<string, unknown>).map(([k, v]) => [TITULOS_SECCION[k] ?? k, v] as [string, unknown]);
  return entradas.length ? entradas : null;
}

const texto = (v: unknown) => (v === null || v === undefined || v === "" ? "Sin dato" : typeof v === "boolean" ? (v ? "Sí" : "No") : String(v));

/** ¿Algún campo o valor de este nodo contiene el término? */
function coincide(clave: string, valor: unknown, termino: string): boolean {
  if (!termino) return true;
  if (clave.toLowerCase().includes(termino)) return true;
  if (valor && typeof valor === "object") return Object.entries(valor as Record<string, unknown>).some(([k, v]) => coincide(k, v, termino));
  return texto(valor).toLowerCase().includes(termino);
}

function Nodo({ valor, termino }: { valor: unknown; termino: string }): ReactNode {
  if (Array.isArray(valor)) {
    return (
      <ol className="flex flex-col gap-2">
        {valor.map((v, i) => (
          <li key={i} className="rounded-[9px] border border-border p-2">
            <Nodo valor={v} termino={termino} />
          </li>
        ))}
      </ol>
    );
  }
  if (valor && typeof valor === "object") {
    const filas = Object.entries(valor as Record<string, unknown>).filter(([k, v]) => coincide(k, v, termino));
    return (
      <dl className="grid grid-cols-[minmax(8rem,auto)_1fr] gap-x-4 gap-y-1 text-xs">
        {filas.map(([k, v]) => (
          <div key={k} className="contents">
            <dt className="font-semibold text-muted-foreground">{k}</dt>
            <dd className="break-all text-flit-primary">{v && typeof v === "object" ? <Nodo valor={v} termino={termino} /> : texto(v)}</dd>
          </div>
        ))}
      </dl>
    );
  }
  return <span className="text-xs">{texto(valor)}</span>;
}

/**
 * C8: visor de la respuesta RUNT completa de una ejecución (D14). Modal del kit con secciones plegables, buscador de
 * campo y el aviso de la Ley 1581. Sin descarga ni exportación. Cada apertura es una lectura auditada en el servidor (C7).
 */
export function VisorRunt({
  abierto,
  onCerrar,
  liquidacionId,
  itemId,
  empresa,
}: {
  abierto: boolean;
  onCerrar: () => void;
  liquidacionId: string;
  itemId: string;
  empresa: string | null;
}) {
  const id = useId();
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [termino, setTermino] = useState("");

  useEffect(() => {
    if (!abierto) return;
    // Quien lo usa lo monta al abrirlo: el estado inicial ya es «cargando».
    const control = new AbortController();
    obtenerRunt(liquidacionId, itemId, { empresa, signal: control.signal }).then(
      (r) => {
        if (!control.signal.aborted) setCarga({ tipo: "listo", secciones: seccionesDe(r) });
      },
      (e: unknown) => {
        if (control.signal.aborted) return;
        if (e && typeof e === "object" && "status" in e && (e as { status: number }).status === 404) setCarga({ tipo: "listo", secciones: null });
        else setCarga({ tipo: "error", texto: mensajeErrorFijo(e, "No se pudo leer la respuesta del RUNT. Intenta de nuevo.") });
      },
    );
    return () => control.abort();
  }, [abierto, liquidacionId, itemId, empresa]);

  const t = termino.trim().toLowerCase();
  let cuerpo: ReactNode;
  if (carga.tipo === "cargando") cuerpo = <VehicleLoader label="Leyendo la respuesta del RUNT…" />;
  else if (carga.tipo === "error") cuerpo = <InlineAlert tone="error">{carga.texto}</InlineAlert>;
  else if (!carga.secciones) cuerpo = <p className="text-sm text-flit-primary">{TEXTO_RUNT_NO_DISPONIBLE}</p>;
  else {
    const visibles = carga.secciones.filter(([k, v]) => coincide(k, v, t));
    cuerpo = (
      <div className="flex flex-col gap-3">
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-buscar`} className={ETIQUETA_CLS}>
            Buscar campo
          </label>
          <input id={`${id}-buscar`} type="search" value={termino} onChange={(e) => setTermino(e.target.value)} className={CAMPO_CLS} autoComplete="off" />
        </div>
        {visibles.length === 0 ? <p className={AYUDA_CLS}>Ningún campo coincide con la búsqueda.</p> : null}
        {visibles.map(([nombre, valor]) => (
          <TarjetaPlegable key={nombre} titulo={nombre} abiertaInicial nivelTitulo={3}>
            <div className="px-4 pb-4">
              <Nodo valor={valor} termino={t} />
            </div>
          </TarjetaPlegable>
        ))}
      </div>
    );
  }

  return (
    <Modal open={abierto} onClose={onCerrar} title="Respuesta RUNT completa" icono="carro" size="xl">
      <div className="flex flex-col gap-3">
        <InlineAlert tone="warning" vivo={false}>
          {AVISO_LEY_1581_RUNT}
        </InlineAlert>
        {cuerpo}
      </div>
    </Modal>
  );
}
