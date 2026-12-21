"use client";

import { useEffect, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { VehicleLoader } from "@flit/ui/Loader";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { ContratoServicio } from "@/components/catalogo/ContratoServicio";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/api";
import { contratoTeorico, type ContratoServicio as Contrato } from "@/lib/catalogo/contrato";
import type { DetalleServicio } from "@/lib/catalogo/repositorio";
import { construirGuiaServicio, MARCADOR_URL_API, urlIdentidadConfigurada } from "@/lib/integracion/guia";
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
  /** Contrato que llega con la habilitación. Sin él se toma del catálogo o se arma como ejemplo teórico. */
  contrato?: Contrato;
  /** El Super Admin probando: entra con su correo y contraseña y consulta en modo prueba, sin cliente de API. */
  prueba?: boolean;
}

/**
 * Cómo consumir por API UN servicio habilitado: el contrato del servicio (solicitud, respuesta y errores) con
 * los pasos y ejemplos para copiar. Nunca muestra credenciales, datos del proveedor ni valores sin enmascarar.
 */
export function GuiaServicioApi({
  codigo,
  nombre,
  campoConsulta,
  onCerrar,
  cargarDetalle = catalogoPorDefecto.obtener,
  claveConsulta,
  camposRespuesta,
  contrato,
  prueba = false,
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

  const contratoVisible = useMemo(() => {
    if (!guia) return null;
    // El servidor siempre lo envía; si faltara, se arma el ejemplo teórico con lo que sí se conoce.
    return (
      contrato ??
      detalle?.contrato ??
      contratoTeorico(codigo, [{ nombre: guia.claveConsulta, origen: "usuario", etiqueta: guia.campoConsulta }], guia.campos)
    );
  }, [contrato, detalle, guia, codigo]);

  const identidad = (urls.desdeServidor ? urls.identidad : urlIdentidadConfigurada()) || "{URL_IDENTIDAD}";
  // La prueba usa la misma ruta de la consulta web; los errores de habilitación y cupo no aplican.
  const rutaPrueba = `/api/v1/iruc/consultas/${codigo}`;
  const contratoFinal =
    prueba && contratoVisible
      ? {
          ...contratoVisible,
          contenido: {
            ...contratoVisible.contenido,
            solicitud: { ...contratoVisible.contenido.solicitud, ruta: rutaPrueba },
            errores: contratoVisible.contenido.errores.filter((e) => e.codigo !== "no_habilitado" && e.codigo !== "cupo_agotado"),
          },
        }
      : contratoVisible;

  return (
    <Modal
      open
      size="xl"
      onClose={onCerrar}
      title={`Consultar «${nombre}» por API`}
      description="Datos para integrar tu sistema con este servicio. Los ejemplos usan su configuración real."
      footer={
        <div className="flex justify-end">
          <Button onClick={onCerrar}>Entendido</Button>
        </div>
      }
    >
      {status === "loading" ? (
        <VehicleLoader label="Cargando el contrato del servicio…" />
      ) : (
        <UiStateBoundary status={status} errorMessage="No se pudo cargar la configuración del servicio." onRetry={() => setIntento((n) => n + 1)}>
          {guia && contratoFinal ? (
            <div className="flex flex-col gap-5">
              {!guia.urlConfigurada ? (
                <InlineAlert tone="warning" title="Falta la dirección de la API">
                  Este ambiente no tiene configurada la dirección de la API externa. Los ejemplos muestran {MARCADOR_URL_API}.
                </InlineAlert>
              ) : null}

              <ContratoServicio
                contrato={contratoFinal}
                baseUrl={guia.baseUrl}
                antesDeSolicitud={
                  prueba ? (
                    <div className="grid gap-3">
                      <TarjetaPaso n={1} titulo="Inicia sesión y copia el accessToken">
                        <Codigo>{`curl -X POST "${identidad}/api/v1/auth/login" \\
  -H "Content-Type: application/json" \\
  -d '{"email": "<tu correo>", "password": "<tu contraseña>"}'`}</Codigo>
                      </TarjetaPaso>
                      <TarjetaPaso n={2} titulo="Envía la consulta">
                        <p className="text-sm text-[color:var(--di-text-secondary)]">
                          En <code className="font-mono text-xs">{guia.claveConsulta}</code> va el valor de «<strong>{guia.campoConsulta}</strong>». Es de prueba: no descuenta cupo, no cobra y
                          no queda en el historial.
                        </p>
                        <Codigo>{`curl -X POST "${guia.baseUrl}${rutaPrueba}" \\
  -H "Authorization: Bearer <accessToken>" \\
  -H "Content-Type: application/json" \\
  -d '${guia.cuerpo}'`}</Codigo>
                      </TarjetaPaso>
                    </div>
                  ) : (
                  <>
                    <div className="grid gap-3 md:grid-cols-2">
                      <TarjetaPaso n={1} titulo="Crea el cliente de API">
                        <p className="text-sm text-[color:var(--di-text-secondary)]">
                          Con «Nuevo cliente de API» obtienes su identificador y su secreto. Guárdalos en el sistema que va a consultar.
                        </p>
                        <Codigo ajustar>{`identificador: int-xxxxxxxxxxxxxxx
secreto:       se muestra una sola vez`}</Codigo>
                      </TarjetaPaso>
                      <TarjetaPaso n={2} titulo="Obtén el token de acceso">
                        <p className="text-sm text-[color:var(--di-text-secondary)]">Envía el identificador y el secreto. Recibes un token válido por 30 minutos.</p>
                        <Codigo ajustar>{`curl -X POST "${guia.baseUrl}/api/v1/external/auth/token" \\
  -H "Content-Type: application/json" \\
  -d '{"clientId": "<identificador>", "clientSecret": "<secreto>"}'`}</Codigo>
                      </TarjetaPaso>
                      <TarjetaPaso n={3} titulo="Envía la consulta" className="md:col-span-2">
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
                    <section aria-labelledby="gs-ejemplos" className="flex flex-col gap-2">
                      <h4 id="gs-ejemplos" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
                        Ejemplo con JavaScript
                      </h4>
                      <Codigo>{guia.javascript}</Codigo>
                    </section>
                  </>
                  )
                }
                despuesDeRespuesta={
                  <section aria-labelledby="gs-recibes" className="flex flex-col gap-2">
                    <h4 id="gs-recibes" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
                      Campos de la respuesta
                    </h4>
                    {guia.campos.length > 0 ? (
                      <table className="w-full text-left text-sm">
                        <thead>
                          <tr className="border-b border-[color:var(--di-border)] text-[color:var(--di-text-secondary)]">
                            <th scope="col" className="py-2 pr-3 font-semibold">Campo en «datos»</th>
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
                  </section>
                }
              />
            </div>
          ) : null}
        </UiStateBoundary>
      )}
    </Modal>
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
