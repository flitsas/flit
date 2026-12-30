"use client";

import { useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { CampoPesos } from "@/components/admin/transit-offices/tarifario/CampoPesos";
import { formatCOP } from "@/lib/format/currency";
import { SIN_MOVER_FOCO } from "./foco";
import { leerMonto, textoGuardado, type FilaMonto } from "./useMontosEditables";

type Destino = "campo" | "deshacer" | "retirar";

/** Situación de la fila en una sola línea; la primera que aplique (spec #15299 §3.2). El error va aparte. */
function describirEstado(fila: FilaMonto, texto: string, choque: boolean, minimo: 0 | 1): string | undefined {
  const { guardado } = fila;
  const leido = leerMonto(texto, 0);
  const valor = "valor" in leido ? leido.valor : undefined;
  if (choque) return `Otra persona lo cambió. Valor actual: ${guardado === null ? "Sin valor" : formatCOP(guardado)}.`;
  if (guardado !== null && valor !== guardado) {
    return valor === null ? `Se retirará al guardar. Antes: ${formatCOP(guardado)}.` : `Antes: ${formatCOP(guardado)}.`;
  }
  if (valor === null) return "Sin valor";
  return valor === 0 && minimo === 0 ? "Sin costo" : undefined;
}

/** Valor de una fila: campo de pesos, su situación y `Deshacer`. Una fila no editable solo deja retirar el valor. */
export function CeldaMonto({
  id,
  fila,
  minimo,
  borrador,
  error,
  cambiada,
  bloqueada,
  onEscribir,
  onError,
  onSalir,
  onDeshacer,
}: {
  id: string;
  fila: FilaMonto;
  minimo: 0 | 1;
  borrador: { texto: string; choque: boolean } | undefined;
  error?: string;
  cambiada: boolean;
  bloqueada: boolean;
  onEscribir: (texto: string) => void;
  onError: (mensaje: string) => void;
  onSalir: () => void;
  onDeshacer: () => void;
}) {
  const texto = borrador?.texto ?? textoGuardado(fila);
  const estado = describirEstado(fila, texto, cambiada && Boolean(borrador?.choque), minimo);
  // El botón pulsado desaparece: el foco pasa al control que ocupa su lugar.
  const [foco, setFoco] = useState<{ destino: Destino } | null>(null);
  // Los errores que marca `Guardar` los resume la barra: solo se anuncia el de un campo que se dejó o donde se pegó.
  const [anunciar, setAnunciar] = useState(false);
  useEffect(() => {
    if (foco) document.getElementById(foco.destino === "campo" ? id : `${id}-${foco.destino}`)?.focus();
  }, [foco, id]);

  return (
    <div
      className="flex w-full min-w-[180px] flex-col items-start gap-1 text-left"
      onBlur={() => {
        setAnunciar(true);
        onSalir();
      }}
    >
      {fila.editable ? (
        <div className="w-full">
          <CampoPesos
            id={id}
            etiqueta={`Valor de ${fila.nombre}, en pesos`}
            etiquetaOculta
            valor={texto}
            onChange={onEscribir}
            onError={(mensaje) => {
              setAnunciar(true);
              onError(mensaje);
            }}
            anunciarError={anunciar}
            ayuda={error ? undefined : estado}
            error={error}
            soloLectura={bloqueada}
          />
        </div>
      ) : (
        <>
          <p>{fila.guardado === null ? "" : formatCOP(fila.guardado)}</p>
          {estado && <p className={HINT_CLS}>{estado}</p>}
          {!cambiada && (
            <Button
              id={`${id}-retirar`}
              variant="ghost"
              size="sm"
              aria-label={`Retirar el valor de ${fila.nombre}`}
              disabled={bloqueada}
              onClick={() => {
                onEscribir("");
                setFoco({ destino: "deshacer" });
              }}
            >
              Retirar valor
            </Button>
          )}
        </>
      )}
      {cambiada && (
        <Button
          id={`${id}-deshacer`}
          variant="ghost"
          size="sm"
          aria-label={`Deshacer el cambio de ${fila.nombre}`}
          disabled={bloqueada}
          onMouseDown={SIN_MOVER_FOCO}
          onClick={() => {
            onDeshacer();
            setFoco({ destino: fila.editable ? "campo" : "retirar" });
          }}
        >
          Deshacer
        </Button>
      )}
    </div>
  );
}
