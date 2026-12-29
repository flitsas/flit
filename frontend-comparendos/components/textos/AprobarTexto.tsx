"use client";

import { useState } from "react";
import { DialogoAprobar } from "@/components/documentos/DialogoAprobar";
import { VistaTexto } from "@/components/textos/VistaTexto";
import { ApiError } from "@/lib/api";
import { textosDp, type AlcanceTexto, type EstadoTextos, type VersionTextoResumen } from "@/lib/textosDp";
import { NOMBRE_VISTA, nombreDeParte, vistasPorVer, type Parte, type VistaTexto as Vista } from "@/lib/textosVista";

const enLista = (x: string[]) => (x.length < 2 ? (x[0] ?? "") : `${x.slice(0, -1).join(", ")} y ${x.at(-1)}`);

/** Se aprueba lo que se vio: el botón espera a que se abra cada escrito donde cambia algo. */
export function AprobarTexto({ alcance, estado, version, cambian, onAprobado, onDevuelto, onCerrar }: {
  alcance: AlcanceTexto;
  estado: EstadoTextos;
  version: VersionTextoResumen;
  /** Las partes distintas de lo que sale hoy. null = hoy no sale nada con qué comparar. */
  cambian: Parte[] | null;
  onAprobado: (e: EstadoTextos) => void;
  /** Se arregla en el editor, no aquí: falta corregir algo u otra persona lo cambió. */
  onDevuelto: (e: ApiError) => void;
  onCerrar: () => void;
}) {
  const porVer = vistasPorVer(cambian);
  const [vistas, setVistas] = useState<ReadonlySet<Vista>>(new Set());
  const faltan = porVer.filter((v) => !vistas.has(v)).map((v) => NOMBRE_VISTA[v]);
  const deFlit = alcance === "flit";
  return (
    <DialogoAprobar
      titulo={deFlit ? "Aprobar el texto de FLIT" : "Aprobar tu texto"}
      aviso={
        <>
          {deFlit
            ? "Desde que lo apruebes, las cartas e insistencias nuevas de todas las empresas sin un texto propio salen con este. A las que tienen uno propio les avisamos que el de FLIT cambió."
            : "Desde que lo apruebes, todas las cartas e insistencias nuevas de tu empresa salen con este texto."}{" "}
          Las que ya salieron conservan el suyo.
          {!deFlit && estado.vigente?.esDeFlit && " Lo que FLIT mejore después en el suyo no cambia el tuyo: te avisamos y tú decides."}
        </>
      }
      accion="Aprobar texto"
      accionOcupada="Aprobando…"
      bloqueo={faltan.length > 0 ? `Antes de aprobar, mira ${enLista(faltan)}.` : null}
      pideNota
      onAprobar={async (nota) => {
        try {
          onAprobado(await textosDp.aprobar(alcance, nota, version.revision));
        } catch (e) {
          if (e instanceof ApiError && (e.status === 409 || e.code === "TEXTO_POR_CORREGIR")) onDevuelto(e);
          else throw e instanceof ApiError ? e : new Error("Se perdió la conexión. Cierra y mira si quedó aprobado antes de intentar de nuevo.");
        }
      }}
      onCerrar={onCerrar}
    >
      {cambian && cambian.length > 0 && (
        <p className="wrap-anywhere text-sm">
          <span className="font-semibold">Cambia frente a lo que sale hoy:</span> {enLista(cambian.map(nombreDeParte))}.
        </p>
      )}
      <VistaTexto version={version} inicial={porVer[0]} onCargada={(v) => setVistas((s) => new Set(s).add(v))} />
    </DialogoAprobar>
  );
}
