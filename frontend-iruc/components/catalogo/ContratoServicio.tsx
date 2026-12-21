"use client";

import { useId, useState, type ReactNode } from "react";
import { Pestanas } from "@flit/ui/Pestanas";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { ETIQUETA_ORIGEN, type ContratoServicio as Contrato } from "@/lib/catalogo/contrato";
import { formatearFechaHora } from "@/lib/formato";
import { BloqueCodigo } from "./BloqueCodigo";

type PestanaContrato = "solicitud" | "respuesta" | "fallos";

interface Props {
  /** La respuesta que se muestra es la de la prueba recién hecha, sin enmascarar. */
  datosReales?: boolean;
  contrato: Contrato;
  /** Nombre de la primera pestaña: «Solicitud» en el asistente, «Cómo pedirlo» en la guía del cliente. */
  etiquetaSolicitud?: string;
  pestanaInicial?: PestanaContrato;
  /** Dirección del ambiente; se antepone a la ruta del contrato. */
  baseUrl?: string;
  /** Contenido propio de quien lo usa, antes de la solicitud y después de la respuesta. */
  antesDeSolicitud?: ReactNode;
  despuesDeRespuesta?: ReactNode;
}

const json = (valor: unknown) => JSON.stringify(valor, null, 2);

/** Contrato de un servicio en tres pestañas: cómo pedirlo, la respuesta correcta y los errores. */
export function ContratoServicio({ contrato, etiquetaSolicitud = "Solicitud", pestanaInicial = "solicitud", baseUrl = "", antesDeSolicitud, despuesDeRespuesta, datosReales = false }: Props) {
  const tituloId = useId();
  const [activa, setActiva] = useState<PestanaContrato>(pestanaInicial);
  const { solicitud, respuestaCorrecta, errores } = contrato.contenido;
  const probado = contrato.origen === "probado";

  const textoSolicitud = [
    `${solicitud.metodo} ${baseUrl}${solicitud.ruta}`,
    ...Object.entries(solicitud.cabeceras).map(([nombre, valor]) => `${nombre}: ${valor}`),
    "",
    json(solicitud.cuerpo),
  ].join("\n");

  return (
    <section aria-labelledby={tituloId} className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <h3 id={tituloId} className="text-sm font-semibold text-[color:var(--di-text-primary)]">
          Contrato del servicio
        </h3>
        <StatusBadge label={ETIQUETA_ORIGEN[contrato.origen]} tone={probado ? "success" : "neutral"} />
        {probado && contrato.probadoEn ? (
          <span className="text-xs text-[color:var(--di-text-secondary)]">Probado el {formatearFechaHora(contrato.probadoEn)}</span>
        ) : null}
      </div>
      <p className="text-xs text-[color:var(--di-text-secondary)]">
        {datosReales
          ? "Respuesta real del proveedor, tal cual llegó. La ve solo usted ahora: no se guarda, y los clientes ven valores de ejemplo."
          : probado
          ? "Ejemplo de la respuesta que recibirá. Los campos son los reales del proveedor; los valores son de relleno."
          : "Ejemplo armado con los campos del servicio, sin llamar al proveedor. Los valores son de ejemplo."}
      </p>
      <Pestanas<PestanaContrato>
        ariaLabel="Contrato del servicio"
        active={activa}
        onChange={setActiva}
        tabs={[
          {
            id: "solicitud",
            label: etiquetaSolicitud,
            content: (
              <div className="flex flex-col gap-4">
                {antesDeSolicitud}
                <BloqueCodigo titulo="Solicitud" codigo={textoSolicitud} />
              </div>
            ),
          },
          {
            id: "respuesta",
            label: `Respuesta correcta (${respuestaCorrecta.estado})`,
            content: (
              <div className="flex flex-col gap-4">
                <BloqueCodigo titulo={`Respuesta ${respuestaCorrecta.estado}`} codigo={json(respuestaCorrecta.cuerpo)} />
                {despuesDeRespuesta}
              </div>
            ),
          },
          {
            id: "fallos",
            label: "Si algo falla",
            content: (
              <div className="overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead>
                    <tr className="border-b border-[color:var(--di-border)] text-[color:var(--di-text-secondary)]">
                      <th scope="col" className="py-2 pr-3 font-semibold">Estado</th>
                      <th scope="col" className="py-2 pr-3 font-semibold">Código</th>
                      <th scope="col" className="py-2 font-semibold">Qué significa</th>
                    </tr>
                  </thead>
                  <tbody>
                    {errores.map((e) => (
                      <tr key={`${e.estado}-${e.codigo}`} className="border-b border-[color:var(--di-border)] align-top">
                        <td className="py-2 pr-3 font-mono text-xs">{e.estado}</td>
                        <td className="py-2 pr-3 font-mono text-xs">{e.codigo}</td>
                        <td className="py-2 text-[color:var(--di-text-secondary)]">
                          {e.mensaje}
                          {e.nota ? <span className="block text-xs font-semibold">{e.nota}</span> : null}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ),
          },
        ]}
      />
    </section>
  );
}
