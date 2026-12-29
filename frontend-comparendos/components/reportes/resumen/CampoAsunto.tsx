"use client";

import { useEffect, useRef } from "react";
import { ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";

/** Un dato que el servidor pone en el asunto al enviar. `valor` es el de hoy, para mostrar cómo llega. */
export interface DatoAsunto {
  id: string;
  marca: string;
  boton: string;
  valor: string;
}

const MAX_ASUNTO = 200;

/** Igual que el servidor: sin importar mayúsculas ni espacios dentro de las llaves. */
export function armarAsunto(texto: string, datos: DatoAsunto[]): string {
  return datos.reduce((s, d) => s.replace(new RegExp(`\\{\\{\\s*${d.id}\\s*\\}\\}`, "gi"), () => d.valor), texto);
}

/** Si después de poner los datos queda una llave, alguno se escribió o se borró a medias y saldría así en el correo. */
export const asuntoConError = (texto: string, datos: DatoAsunto[]): boolean => /[{}]/.test(armarAsunto(texto, datos.map((d) => ({ ...d, valor: "" }))));

/** El asunto sin tener que saber de variables: vacío sale el de siempre, los datos se ponen con botones y se ve cómo llega. */
export function CampoAsunto({ prefijo, valor, porDefecto, datos, onCambio, onError }: {
  prefijo: string;
  valor: string;
  porDefecto: string;
  datos: DatoAsunto[];
  onCambio: (asunto: string) => void;
  onError: (hay: boolean) => void;
}) {
  const campo = useRef<HTMLInputElement>(null);
  const mal = asuntoConError(valor, datos);
  useEffect(() => onError(mal), [mal, onError]);

  const poner = (texto: string, cursor: number) => {
    if (texto.length > MAX_ASUNTO) return;
    onCambio(texto);
    requestAnimationFrame(() => {
      campo.current?.focus();
      campo.current?.setSelectionRange(cursor, cursor);
    });
  };
  const insertar = (marca: string) => {
    const inicio = campo.current?.selectionStart ?? valor.length;
    const fin = campo.current?.selectionEnd ?? inicio;
    poner(`${valor.slice(0, inicio)}${marca}${valor.slice(fin)}`, inicio + marca.length);
  };
  const boton = "min-h-9 rounded-full border border-[color:var(--di-border-control)] bg-card px-3 text-xs font-semibold text-[color:var(--di-action)] hover:bg-secondary focus-visible:outline-2 focus-visible:outline-[var(--di-action)]";

  return (
    <div className="flex min-w-0 flex-col gap-1.5">
      <label className={ETIQUETA_CLS}>
        Asunto (opcional)
        <input
          ref={campo}
          type="text"
          className={INPUT_CLS}
          value={valor}
          maxLength={MAX_ASUNTO}
          placeholder="Déjalo vacío para usar el de siempre"
          aria-describedby={`${prefijo}-asunto-ayuda`}
          aria-invalid={mal || undefined}
          onChange={(e) => onCambio(e.target.value)}
          data-testid={`${prefijo}-asunto`}
        />
      </label>
      <div className="flex flex-wrap items-center gap-2">
        <span className="text-[11px] text-muted-foreground">Agregar al asunto:</span>
        {datos.map((d) => (
          <button key={d.id} type="button" onClick={() => insertar(d.marca)} aria-label={`Agregar al asunto: ${d.boton}`} className={boton} data-testid={`${prefijo}-asunto-${d.id}`}>
            {d.boton}
          </button>
        ))}
        {valor !== "" && (
          <button type="button" onClick={() => poner("", 0)} className="min-h-9 px-1 text-xs font-semibold text-[color:var(--di-action)] underline" data-testid={`${prefijo}-asunto-siempre`}>
            Usar el de siempre
          </button>
        )}
      </div>
      <p id={`${prefijo}-asunto-ayuda`} role={mal ? "alert" : undefined} className={`m-0 break-words text-xs ${mal ? "text-destructive" : "text-muted-foreground"}`} data-testid={`${prefijo}-asunto-ayuda`}>
        {mal ? (
          "Hay un dato incompleto en el asunto. Bórralo y agrégalo con los botones."
        ) : (
          <>
            Si sale hoy, llega así: <span className="font-semibold text-flit-primary">{armarAsunto(valor.trim() || porDefecto, datos)}</span>
          </>
        )}
      </p>
    </div>
  );
}
