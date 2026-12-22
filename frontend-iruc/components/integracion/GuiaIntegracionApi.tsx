"use client";

import { useMemo } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { construirGuia } from "@/lib/integracion/guia";
import { useUrlsPublicasIruc } from "@/components/integracion/UrlsPublicasIruc";

interface Servicio {
  codigo: string;
  nombre: string;
}

interface Props {
  /** Servicio del catálogo para el que se muestra la guía. Sin él, la guía usa un marcador para el código. */
  servicio?: Servicio;
  onCerrar: () => void;
}

/** Cómo consumir la API de IRUC: token de acceso, consulta, respuestas y ejemplos listos para copiar. */
export function GuiaIntegracionApi({ servicio, onCerrar }: Props) {
  return (
    <Modal
      open
      size="xl"
      onClose={onCerrar}
      title={servicio ? `Consultar «${servicio.nombre}» por API` : "Cómo consultar IRUC por API"}
      description="Autenticación y consulta desde tu sistema. Los ejemplos usan los datos de este ambiente."
      footer={
        <div className="flex justify-end">
          <Button onClick={onCerrar}>Entendido</Button>
        </div>
      }
    >
      <CuerpoGuiaIntegracionApi servicio={servicio} />
    </Modal>
  );
}

/** Contenido de la guía general de la API. Lo usa el modal «Cómo integrar» y la pestaña «Probar por API». */
export function CuerpoGuiaIntegracionApi({ servicio, superAdmin = false }: { servicio?: Servicio; superAdmin?: boolean }) {
  const urls = useUrlsPublicasIruc();
  const guia = useMemo(
    () => construirGuia({ servicio: servicio?.codigo, ...(urls.desdeServidor ? { baseUrl: urls.api } : {}) }),
    [servicio?.codigo, urls.desdeServidor, urls.api],
  );
  const pasos = superAdmin
    ? [
        "No necesitas crear un cliente: usa el token de tu sesión de Super Admin.",
        "Consulta con ese token en el encabezado Authorization.",
        "Como Super Admin la consulta es de prueba: no descuenta cupo, no cobra y no deja historial.",
      ]
    : guia.pasos;
  const consultaCurl = [
    `curl -X POST "${guia.baseUrl}${guia.rutaConsulta}" \\`,
    '  -H "Authorization: Bearer TU_TOKEN" \\',
    '  -H "Content-Type: application/json" \\',
    `  -d '{"dato": "ABC123"}'`,
  ].join("\n");
  const consultaJs = [
    `const respuesta = await fetch("${guia.baseUrl}${guia.rutaConsulta}", {`,
    '  method: "POST",',
    '  headers: { Authorization: "Bearer TU_TOKEN", "Content-Type": "application/json" },',
    '  body: JSON.stringify({ dato: "ABC123" }),',
    "});",
    "const datos = await respuesta.json();",
  ].join("\n");

  return (
  <div className="flex flex-col gap-5">
    {!guia.urlConfigurada ? (
      <InlineAlert tone="warning" title="Falta la dirección de la API">
        Este ambiente no tiene configurada la dirección de la API externa (NEXT_PUBLIC_IRUC_API_EXTERNA_URL). Los ejemplos
        muestran {guia.baseUrl} hasta que se configure.
      </InlineAlert>
    ) : null}

    <section aria-labelledby="guia-pasos" className="flex flex-col gap-2">
      <h3 id="guia-pasos" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
        Pasos
      </h3>
      <ol className="list-decimal space-y-1 pl-5 text-sm text-[color:var(--di-text-secondary)]">
        {pasos.map((paso) => (
          <li key={paso}>{paso}</li>
        ))}
      </ol>
    </section>

    <section aria-labelledby="guia-rutas" className="flex flex-col gap-2">
      <h3 id="guia-rutas" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
        Rutas y datos
      </h3>
      {superAdmin ? null : (
        <>
          <Dato titulo="1. Obtener el token de acceso — POST" valor={`${guia.baseUrl}${guia.rutaPase}`} />
          <Dato titulo="   Cuerpo" valor={guia.cuerpoPase} />
          <Dato titulo="   Respuesta" valor={guia.respuestaPase} />
        </>
      )}
      <Dato titulo={superAdmin ? "Consultar — POST" : "2. Consultar — POST"} valor={`${guia.baseUrl}${guia.rutaConsulta}`} />
      <Dato
        titulo="   Encabezado"
        valor={superAdmin ? "Authorization: Bearer <token de tu sesión de Super Admin>" : "Authorization: Bearer <accessToken del paso 1>"}
      />
      <Dato titulo="   Cuerpo" valor={guia.cuerpoConsulta} />
      <Dato titulo="   Respuesta 200" valor={guia.respuestaExito} />
    </section>

    <section aria-labelledby="guia-respuestas" className="flex flex-col gap-2">
      <h3 id="guia-respuestas" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
        Códigos de respuesta
      </h3>
      <table className="w-full text-left text-sm">
        <thead>
          <tr className="border-b border-[color:var(--di-border)] text-[color:var(--di-text-secondary)]">
            <th className="py-2 pr-3 font-semibold">Código</th>
            <th className="py-2 font-semibold">Significado</th>
          </tr>
        </thead>
        <tbody>
          {guia.respuestas.map((fila) => (
            <tr key={fila.codigo} className="border-b border-[color:var(--di-border)]">
              <td className="whitespace-nowrap py-2 pr-3 font-mono text-xs">{fila.codigo}</td>
              <td className="py-2 text-[color:var(--di-text-secondary)]">{fila.significado}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>

    <section aria-labelledby="guia-ejemplos" className="flex flex-col gap-2">
      <h3 id="guia-ejemplos" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
        Ejemplo con curl
      </h3>
      <Codigo>{superAdmin ? consultaCurl : guia.curl}</Codigo>
      <h3 className="text-sm font-semibold text-[color:var(--di-text-primary)]">Ejemplo con JavaScript</h3>
      <Codigo>{superAdmin ? consultaJs : guia.javascript}</Codigo>
    </section>
  </div>
  );
}

function Dato({ titulo, valor }: { titulo: string; valor: string }) {
  return (
    <div className="flex flex-col gap-0.5">
      <span className="whitespace-pre text-xs font-semibold text-[color:var(--di-text-secondary)]">{titulo}</span>
      <code className="break-all rounded-[9px] bg-[color:var(--di-surface)] px-3 py-2 font-mono text-xs text-[color:var(--di-text-primary)]">
        {valor}
      </code>
    </div>
  );
}

function Codigo({ children }: { children: string }) {
  return (
    <pre className="overflow-x-auto rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] p-3 font-mono text-xs leading-relaxed text-[color:var(--di-text-primary)]">
      {children}
    </pre>
  );
}
