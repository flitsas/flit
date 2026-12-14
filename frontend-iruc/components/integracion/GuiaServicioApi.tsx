"use client";

import { useEffect, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/api";
import type { DetalleServicio } from "@/lib/catalogo/repositorio";
import { construirGuiaServicio, MARCADOR_URL_API } from "@/lib/integracion/guia";
import { useUrlsPublicasIruc } from "@/components/integracion/UrlsPublicasIruc";
import { TarjetaPaso } from "./Tarjetas";

interface Props {
  codigo: string;
  nombre: string;
  /** Nombre del dato que escribe quien consulta. Si no viene, se toma del catálogo. */
  campoConsulta?: string;
  onCerrar: () => void;
  /** Permite cambiar la fuente del catálogo en pruebas. */
  cargarDetalle?: (codigo: string) => Promise<DetalleServicio>;
  /** Clave del JSON y campos de respuesta ya conocidos (la compañía los recibe con su habilitación; no lee el catálogo). */
  claveConsulta?: string;
  camposRespuesta?: string[];
}

/**
 * Cómo consumir por API UN servicio habilitado: qué escribir en `dato`, qué campos devuelve (los nombres que IRUC muestra)
 * y ejemplos listos para copiar. Sale de la configuración real del servicio en el catálogo.
 */
export function GuiaServicioApi({
  codigo,
  nombre,
  campoConsulta,
  onCerrar,
  cargarDetalle = catalogoPorDefecto.obtener,
  claveConsulta,
  camposRespuesta,
}: Props) {
  const precargada = claveConsulta !== undefined;
  const [estado, setEstado] = useState<{ clave: string; detalle: DetalleServicio | null; error: boolean }>({ clave: "", detalle: null, error: false });
  const [intento, setIntento] = useState(0);
  const clave = `${codigo}|${intento}`;

  useEffect(() => {
    if (precargada) return;
    let vigente = true;
    const claveActual = `${codigo}|${intento}`;
    cargarDetalle(codigo)
      .then((detalle) => vigente && setEstado({ clave: claveActual, detalle, error: false }))
      .catch(() => vigente && setEstado({ clave: claveActual, detalle: null, error: true }));
    return () => {
      vigente = false;
    };
  }, [codigo, intento, cargarDetalle, precargada]);

  const listo = precargada || estado.clave === clave;
  const status: UiStatus = !listo ? "loading" : !precargada && estado.error ? "error" : "ready";
  const detalle = listo && !precargada ? estado.detalle : null;

  const urls = useUrlsPublicasIruc();
  const guia = useMemo(() => {
    const base = urls.desdeServidor ? { baseUrl: urls.api } : {};
    if (precargada) {
      return construirGuiaServicio({ ...base, codigo, campoConsulta: campoConsulta || "dato", claveConsulta, campos: camposRespuesta ?? [] });
    }
    if (!detalle) return null;
    const campos = detalle.borrador.mapeo.map((m) => m.campoIruc);
    const parametro = detalle.borrador.parametros.find((p) => p.origen === "usuario");
    const deCatalogo = parametro?.etiqueta ?? "";
    // La clave del JSON es el nombre que el servicio define para el proveedor.
    return construirGuiaServicio({ ...base, codigo, campoConsulta: campoConsulta || deCatalogo, claveConsulta: parametro?.nombre ?? "dato", campos });
  }, [detalle, codigo, campoConsulta, precargada, claveConsulta, camposRespuesta, urls.desdeServidor, urls.api]);

  return (
    <Modal
      open
      size="xl"
      onClose={onCerrar}
      title={`Consultar «${nombre}» por API`}
      description="Lo que necesita tu sistema para consultar este servicio. Los ejemplos usan su configuración real."
      footer={
        <div className="flex justify-end">
          <Button onClick={onCerrar}>Entendido</Button>
        </div>
      }
    >
      <UiStateBoundary status={status} errorMessage="No se pudo cargar la configuración del servicio." onRetry={() => setIntento((n) => n + 1)}>
        {guia ? (
          <div className="flex flex-col gap-5">
            {!guia.urlConfigurada ? (
              <InlineAlert tone="warning" title="Falta la dirección de la API">
                Este ambiente no tiene configurada la dirección de la API externa. Los ejemplos muestran {MARCADOR_URL_API}.
              </InlineAlert>
            ) : null}

            <div className="grid gap-3 md:grid-cols-2">
              <TarjetaPaso n={1} titulo="Crea el cliente">
                <p className="text-sm text-[color:var(--di-text-secondary)]">
                  Con «+ Nuevo cliente de API» obtienes su identificador y su secreto. Guárdalos en el sistema que va a consultar.
                </p>
                <Codigo ajustar>{`identificador: int-xxxxxxxxxxxxxxx
secreto:       se muestra una sola vez`}</Codigo>
              </TarjetaPaso>
              <TarjetaPaso n={2} titulo="Pide el pase">
                <p className="text-sm text-[color:var(--di-text-secondary)]">Cambia el identificador y el secreto por un token de 30 minutos.</p>
                <Codigo ajustar>{`curl -X POST "${guia.baseUrl}/api/v1/external/auth/token" \\
  -H "Content-Type: application/json" \\
  -d '{"clientId": "<identificador>", "clientSecret": "<secreto>"}'`}</Codigo>
              </TarjetaPaso>
              <TarjetaPaso n={3} titulo="Consulta este servicio" className="md:col-span-2">
                <p className="text-sm text-[color:var(--di-text-secondary)]">
                  En <code className="font-mono text-xs">{guia.claveConsulta}</code> va el valor de «<strong>{guia.campoConsulta}</strong>». Envía el token en el encabezado
                  Authorization. Cada consulta descuenta cupo de la compañía y queda en el historial como «Integración (API)».
                </p>
                <Codigo>{`curl -X POST "${guia.baseUrl}${guia.ruta}" \\
  -H "Authorization: Bearer <accessToken>" \\
  -H "Content-Type: application/json" \\
  -d '${guia.cuerpo}'`}</Codigo>
              </TarjetaPaso>
            </div>

            <section aria-labelledby="gs-recibes" className="flex flex-col gap-2">
              <h3 id="gs-recibes" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
                Qué recibes
              </h3>
              {guia.campos.length > 0 ? (
                <table className="w-full text-left text-sm">
                  <thead>
                    <tr className="border-b border-[color:var(--di-border)] text-[color:var(--di-text-secondary)]">
                      <th className="py-2 pr-3 font-semibold">Campo en «datos»</th>
                    </tr>
                  </thead>
                  <tbody>
                    {guia.campos.map((campo) => (
                      <tr key={campo} className="border-b border-[color:var(--di-border)]">
                        <td className="py-2 font-mono text-xs">{campo}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              ) : (
                <p className="text-sm text-[color:var(--di-text-secondary)]">Este servicio devuelve la respuesta completa del proveedor.</p>
              )}
              <Bloque titulo="Respuesta 200 (ejemplo)" valor={guia.respuestaEjemplo} />
              <p className="text-xs text-[color:var(--di-text-secondary)]">
                «datos» llega como objeto JSON, listo para usar. Los errores (400, 403, 404, 409, 502) son los de la guía
                general de IRUC.
              </p>
            </section>

            <section aria-labelledby="gs-ejemplos" className="flex flex-col gap-2">
              <h3 id="gs-ejemplos" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
                Ejemplo con JavaScript
              </h3>
              <Codigo>{guia.javascript}</Codigo>
            </section>

          </div>
        ) : null}
      </UiStateBoundary>
    </Modal>
  );
}

function Bloque({ titulo, valor }: { titulo: string; valor: string }) {
  return (
    <div className="flex flex-col gap-0.5">
      <span className="text-xs font-semibold text-[color:var(--di-text-secondary)]">{titulo}</span>
      <code className="break-all rounded-[9px] bg-[color:var(--di-surface)] px-3 py-2 font-mono text-xs text-[color:var(--di-text-primary)]">
        {valor}
      </code>
    </div>
  );
}

function Codigo({ children, ajustar = false }: { children: string; ajustar?: boolean }) {
  const ajuste = ajustar ? "whitespace-pre-wrap break-words" : "overflow-x-auto whitespace-pre";
  return (
    <pre className={`${ajuste} rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] p-3 font-mono text-xs leading-relaxed text-[color:var(--di-text-primary)]`}>
      {children}
    </pre>
  );
}
