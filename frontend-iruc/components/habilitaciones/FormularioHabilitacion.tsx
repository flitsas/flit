"use client";

import Link from "next/link";
import { useEffect, useId, useMemo, useState, type ReactNode } from "react";
import { useRouter } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { ZonaArrastre } from "@flit/ui/ZonaArrastre";
import { ConAvisos, useToast } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import { WIZARD_INPUT, WIZARD_LABEL } from "@/components/catalogo/wizard-field-styles";
import { formatearEntradaPesos, formatearNumero, formatearPesos, soloDigitos } from "@/lib/formato";
import { habilitaciones as repoPorDefecto, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import {
  ECONTRATO_AYUDA,
  ECONTRATO_CARGADO,
  ECONTRATO_EXTENSIONES,
  ECONTRATO_MAX_BYTES,
  ECONTRATO_VACIO,
  errorDelArchivo,
  mensajeGuardado,
} from "@/lib/habilitaciones/econtrato";
import { leyendaCupo } from "@/lib/habilitaciones/recarga";
import type { ClienteOpcion, PreciosCliente, ServicioOpcion } from "@/lib/habilitaciones/tipos";

/** Valor especial del selector de cliente: la compañía no aparece en la lista y su código se pega a mano. */
export const OTRA_COMPANIA = "__otra__";

interface Campos {
  /** Id de la compañía, o `OTRA_COMPANIA` para pegar el código a mano. */
  cliente: string;
  /** Solo con «Otra compañía»: código (tenant) de la compañía. */
  codigoCompania?: string;
  /** Solo con «Otra compañía»: nombre con el que aparecerá en el listado. */
  nombreCliente?: string;
  servicio: string;
  precio: string;
  cupo: string;
  inicio: string;
  fin: string;
  correo: string;
}

type Errores = Partial<Record<keyof Campos, string>>;

const CAMPOS_VACIOS: Campos = { cliente: "", codigoCompania: "", nombreCliente: "", servicio: "", precio: "", cupo: "", inicio: "", fin: "", correo: "" };
const ERROR_CLS = "text-xs font-medium text-flit-alert";
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const AYUDA_CLS = "text-xs text-[color:var(--di-text-tertiary)]";
const BLOQUE = "flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-white p-4";
const CORREO = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const CODIGO = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Validación en pantalla: mismas reglas que core-iruc, con mensajes para el administrador. */
export function validarHabilitacion(c: Campos, hoy: string): Errores {
  const e: Errores = {};
  if (c.cliente === OTRA_COMPANIA) {
    if (!CODIGO.test((c.codigoCompania ?? "").trim())) e.codigoCompania = "Pega el código de la compañía: son 36 caracteres, por ejemplo 3f2504e0-4f89-11d3-9a0c-0305e82c3301.";
    if (!(c.nombreCliente ?? "").trim()) e.nombreCliente = "Escribe el nombre de la compañía para reconocerla en el listado.";
  } else if (!c.cliente) {
    e.cliente = "Elige la compañía a la que habilitas el servicio.";
  }
  if (!c.servicio) e.servicio = "Elige el servicio que va a consultar.";
  const precio = Number(c.precio);
  if (c.precio.trim() === "") e.precio = "Escribe cuánto cobras por cada consulta.";
  else if (!Number.isFinite(precio) || precio <= 0) e.precio = "El precio debe ser mayor que cero.";
  const cupo = Number(c.cupo);
  if (c.cupo.trim() === "") e.cupo = "Escribe cuántas consultas incluye el cupo.";
  else if (!Number.isInteger(cupo) || cupo <= 0) e.cupo = "Usa un número entero mayor que cero, por ejemplo 100.";
  const inicio = c.inicio || hoy;
  if (c.fin && c.fin < inicio) e.fin = "La fecha de fin no puede ser anterior a la de inicio.";
  if (c.correo.trim() && !CORREO.test(c.correo.trim())) e.correo = "Escribe un correo válido, por ejemplo operaciones@empresa.com.";
  return e;
}

function hoyBogota(): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota", year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date());
}

function Paso({ numero, pregunta, ayuda, children }: { numero: number; pregunta: string; ayuda?: string; children: ReactNode }) {
  return (
    <fieldset className={BLOQUE}>
      <legend className="flex items-center gap-2 px-1 text-sm font-bold text-[color:var(--di-text-primary)]">
        <span aria-hidden="true" className="flex h-6 w-6 items-center justify-center rounded-full bg-[color:var(--di-action)] text-xs text-[color:var(--di-on-action)]">
          {numero}
        </span>
        {pregunta}
      </legend>
      {ayuda ? <p className={AYUDA_CLS}>{ayuda}</p> : null}
      {children}
    </fieldset>
  );
}

function Etiqueta({ id, children }: { id: string; children: ReactNode }) {
  return (
    <span id={id} className={WIZARD_LABEL}>
      {children}
    </span>
  );
}

/** Habilitar un servicio a un cliente en cinco pasos claros. Un resumen muestra cuánto cupo recibe el cliente. Solo Super Admin. */
export function FormularioHabilitacion({ repo = repoPorDefecto }: { repo?: HabilitacionesRepositorio }) {
  return (
    <ConAvisos>
      <Formulario repo={repo} />
    </ConAvisos>
  );
}

function Formulario({ repo }: { repo: HabilitacionesRepositorio }) {
  const avisar = useToast().show;
  const [econtrato, setEcontrato] = useState<File | null>(null);
  const [errorEcontrato, setErrorEcontrato] = useState<string | undefined>(undefined);
  const id = useId();
  const router = useRouter();
  const [campos, setCampos] = useState<Campos>(CAMPOS_VACIOS);
  const [errores, setErrores] = useState<Errores>({});
  const [clientes, setClientes] = useState<ClienteOpcion[]>([]);
  const [servicios, setServicios] = useState<ServicioOpcion[]>([]);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [intento, setIntento] = useState(0);
  const [enviando, setEnviando] = useState(false);
  const [falla, setFalla] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);

  useEffect(() => {
    let vigente = true;
    // La lista de compañías puede no estar disponible: se usan también las que ya tienen habilitaciones.
    Promise.allSettled([repo.servicios(), repo.listar(), repo.clientes()]).then(([s, habilitadas, compañias]) => {
      if (!vigente) return;
      if (s.status === "rejected") {
        setStatus("error");
        return;
      }
      // Con la lista de compañías disponible, solo aparecen las compañías con IRUC encendido y con su nombre oficial de la
      // plataforma. El nombre guardado en una habilitación vieja puede estar desactualizado, así que solo se usa como
      // respaldo cuando la lista no responde.
      const conocidas = new Map<string, string>();
      if (habilitadas.status === "fulfilled" && compañias.status === "rejected") {
        habilitadas.value.forEach((h) => conocidas.set(h.tenantId, h.cliente));
      }
      if (compañias.status === "fulfilled") compañias.value.forEach((c) => conocidas.set(c.id, c.nombre));
      setClientes([...conocidas].map(([valor, nombre]) => ({ id: valor, nombre })).sort((a, b) => a.nombre.localeCompare(b.nombre, "es")));
      setServicios(s.value);
      setAviso(compañias.status === "rejected" ? "La lista de compañías no está disponible por ahora. Si no aparece la tuya, elige «Otra compañía» y pega su código." : null);
      setStatus("ready");
    });
    return () => {
      vigente = false;
    };
  }, [repo, intento]);

  const manual = campos.cliente === OTRA_COMPANIA;
  const set = (cambios: Partial<Campos>) => {
    setCampos((prev) => ({ ...prev, ...cambios }));
    setFalla(null);
    setErrores((prev) => {
      const siguiente = { ...prev };
      Object.keys(cambios).forEach((k) => delete siguiente[k as keyof Campos]);
      return siguiente;
    });
  };

  // Precios del cliente para el servicio elegido: se buscan cuando cambian cliente o servicio.
  const tenantElegido = manual ? (campos.codigoCompania ?? "").trim() : campos.cliente;
  const claveDePrecios = `${tenantElegido}|${campos.servicio}`;
  const [precios, setPrecios] = useState<{ clave: string; valor: PreciosCliente | null } | null>(null);
  useEffect(() => {
    if (!UUID.test(tenantElegido) || !campos.servicio) return;
    let vigente = true;
    repo
      .preciosDe(tenantElegido, campos.servicio)
      .then((valor) => {
        if (!vigente) return;
        setPrecios({ clave: claveDePrecios, valor });
        // Con precio pactado, el campo lo trae escrito; si el admin ya escribió algo, no se pisa.
        if (valor.pactado !== null) setCampos((prev) => (prev.precio.trim() === "" ? { ...prev, precio: String(valor.pactado) } : prev));
      })
      .catch(() => vigente && setPrecios({ clave: claveDePrecios, valor: null }));
    return () => {
      vigente = false;
    };
  }, [repo, tenantElegido, campos.servicio, claveDePrecios]);
  const preciosActuales = precios?.clave === claveDePrecios ? precios.valor : null;

  const elegirEcontrato = (archivo: File | null) => {
    setFalla(null);
    if (archivo && archivo.size === 0) {
      setErrorEcontrato(ECONTRATO_VACIO);
      return;
    }
    setErrorEcontrato(undefined);
    setEcontrato(archivo);
    if (archivo) avisar(ECONTRATO_CARGADO);
  };

  const cupo = Number(campos.cupo);
  const precio = Number(campos.precio);
  const valorCupo = cupo > 0 && precio > 0 ? cupo * precio : null;
  const nombreElegido = manual ? (campos.nombreCliente ?? "").trim() : (clientes.find((c) => c.id === campos.cliente)?.nombre ?? "");
  const resumenVigencia = campos.fin ? `hasta el ${formatearFecha(campos.fin)}` : campos.inicio ? `desde el ${formatearFecha(campos.inicio)}, sin fecha de fin` : "desde hoy, sin fecha de fin";

  const enviar = async () => {
    const hoy = hoyBogota();
    const e = validarHabilitacion(campos, hoy);
    setErrores(e);
    if (Object.keys(e).length > 0) {
      setFalla("Revisa los campos marcados en rojo. Puedes ir al paso que tenga el problema.");
      return;
    }
    setEnviando(true);
    setFalla(null);
    try {
      const creada = await repo.crear({
        tenantId: manual ? (campos.codigoCompania ?? "").trim() : campos.cliente,
        nombreCliente: nombreElegido,
        servicio: campos.servicio,
        precio,
        cupo,
        inicio: campos.inicio || hoy,
        fin: campos.fin || null,
        correoAvisos: campos.correo.trim(),
        ...(econtrato ? { econtrato } : {}),
      });
      avisar(creada.mensaje ?? mensajeGuardado(econtrato?.name ?? null));
      router.push("/habilitaciones");
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) {
        // La sesión de IRUC se venció o la API la rechazó: no es un fallo de los datos ni del servicio.
        setFalla("Tu sesión venció y no se guardó la habilitación. Vuelve a iniciar sesión y crea de nuevo. No se cobró ni se sumó nada.");
      } else if (err instanceof ApiError && err.status === 409) {
        setFalla(`${nombreElegido || "Esa compañía"} ya tiene habilitado este servicio. Edita o recarga la habilitación existente.`);
      } else if (err instanceof ApiError && err.errores?.econtrato) {
        setErrorEcontrato(err.errores.econtrato[0]);
        setFalla("No se guardó la habilitación: revisa el econtrato. Puedes quitarlo y agregarlo después.");
      } else if (err instanceof ApiError && [403, 404, 415, 503].includes(err.status)) {
        setFalla(`No se guardó la habilitación. ${errorDelArchivo(err)}`);
      } else if (err instanceof ApiError && err.errores) {
        const mapa: Errores = {};
        if (err.errores.cliente || err.errores.nombreCliente) mapa.cliente = err.errores.cliente?.[0] ?? err.errores.nombreCliente?.[0];
        if (err.errores.servicio) mapa.servicio = err.errores.servicio[0];
        if (err.errores.precio) mapa.precio = err.errores.precio[0];
        if (err.errores.cupo) mapa.cupo = err.errores.cupo[0];
        if (err.errores.fin) mapa.fin = err.errores.fin[0];
        setErrores(mapa);
        setFalla(Object.keys(mapa).length > 0 ? "Revisa los campos marcados en rojo." : "No se pudo guardar. Revisa los datos e intenta de nuevo.");
      } else {
        setFalla("No se pudo guardar la habilitación. Intenta de nuevo; no se cobró ni se sumó nada.");
      }
    } finally {
      setEnviando(false);
    }
  };

  const opcionesCliente = [...clientes.map((c) => ({ value: c.id, label: c.nombre })), { value: OTRA_COMPANIA, label: "Otra compañía (pegar su código)" }];
  const opcionesServicio = servicios.map((s) => ({ value: s.codigo, label: s.nombre }));

  return (
    <section aria-labelledby="titulo-habilitar" className="flex min-w-0 flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-habilitar"
        aria-labelledby="titulo-habilitar"
        titulo="Habilitar servicio a un cliente"
        descripcion="Elige la compañía, el servicio y cuántas consultas le vendes. Al terminar, el cliente ya puede consultar"
        icono="empresas"
      />

      <UiStateBoundary status={status} errorMessage="No se pudo abrir el formulario. Revisa tu conexión e intenta de nuevo." onRetry={() => {
          setStatus("loading");
          setIntento((n) => n + 1);
        }}>
        <div className="grid min-w-0 gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(16rem,22rem)]">
          <form
            noValidate
            className="flex min-w-0 flex-col gap-4"
            onSubmit={(ev) => {
              ev.preventDefault();
              void enviar();
            }}
          >
            {aviso ? <InlineAlert tone="warning">{aviso}</InlineAlert> : null}
            {falla ? <InlineAlert tone="error">{falla}</InlineAlert> : null}

            <Paso numero={1} pregunta="¿Para qué compañía?" ayuda="Elige una de la lista. Si no aparece, elige «Otra compañía» y pega su código.">
              <Etiqueta id={`${id}-cliente-etiqueta`}>Compañía</Etiqueta>
              <SearchableSelect
                id={`${id}-cliente`}
                label="Compañía"
                hideLabel
                options={opcionesCliente}
                value={campos.cliente}
                placeholder="Busca o elige la compañía"
                onChange={(v) => set({ cliente: v, codigoCompania: "", nombreCliente: "" })}
              />
              {errores.cliente ? <span role="alert" className={ERROR_CLS}>{errores.cliente}</span> : null}
              {manual ? (
                <div className="grid gap-4 sm:grid-cols-2">
                  <div className="flex flex-col gap-1.5">
                    <label htmlFor={`${id}-nombre`} className={WIZARD_LABEL}>Nombre de la compañía</label>
                    <input
                      id={`${id}-nombre`}
                      className={WIZARD_INPUT}
                      value={campos.nombreCliente ?? ""}
                      aria-invalid={!!errores.nombreCliente}
                      onChange={(e) => set({ nombreCliente: e.target.value })}
                    />
                    {errores.nombreCliente ? <span role="alert" className={ERROR_CLS}>{errores.nombreCliente}</span> : <span className={AYUDA_CLS}>Cómo la verás en el listado.</span>}
                  </div>
                  <div className="flex flex-col gap-1.5">
                    <label htmlFor={`${id}-codigo`} className={WIZARD_LABEL}>Código de la compañía</label>
                    <input
                      id={`${id}-codigo`}
                      className={`${WIZARD_INPUT} font-mono text-sm`}
                      placeholder="3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                      value={campos.codigoCompania ?? ""}
                      aria-invalid={!!errores.codigoCompania}
                      onChange={(e) => set({ codigoCompania: e.target.value })}
                    />
                    {errores.codigoCompania ? <span role="alert" className={ERROR_CLS}>{errores.codigoCompania}</span> : <span className={AYUDA_CLS}>Pídelo a la compañía o a soporte FLIT.</span>}
                  </div>
                </div>
              ) : null}
            </Paso>

            <Paso numero={2} pregunta="¿Qué servicio puede consultar?" ayuda="Solo aparecen los servicios activos del catálogo.">
              <Etiqueta id={`${id}-servicio-etiqueta`}>Servicio</Etiqueta>
              <SearchableSelect
                id={`${id}-servicio`}
                label="Servicio"
                hideLabel
                options={opcionesServicio}
                value={campos.servicio}
                placeholder="Busca o elige el servicio"
                onChange={(v) => set({ servicio: v })}
              />
              {errores.servicio ? <span role="alert" className={ERROR_CLS}>{errores.servicio}</span> : null}
              {servicios.length === 0 ? <span className={AYUDA_CLS}>Todavía no hay servicios activos. Actívalo primero en el catálogo.</span> : null}
            </Paso>

            <Paso numero={3} pregunta="¿Cuánto cuesta y cuántas consultas incluye?" ayuda="Lo que le cobras por cada consulta y cuántas consultas incluye el cupo.">
              <div className="grid gap-4 sm:grid-cols-2">
                <div className="flex flex-col gap-1.5">
                  <label htmlFor={`${id}-cupo`} className={WIZARD_LABEL}>Consultas que incluye</label>
                  <input
                    id={`${id}-cupo`}
                    inputMode="numeric"
                    placeholder="Ej.: 100"
                    className={WIZARD_INPUT}
                    value={campos.cupo}
                    aria-invalid={!!errores.cupo}
                    onChange={(e) => set({ cupo: e.target.value.replace(/\D/g, "") })}
                  />
                  {errores.cupo ? <span role="alert" className={ERROR_CLS}>{errores.cupo}</span> : <span className={AYUDA_CLS}>Cuando las use todas, el cliente queda bloqueado.</span>}
                </div>
                <div className="flex flex-col gap-1.5">
                  <label htmlFor={`${id}-precio`} className={WIZARD_LABEL}>Precio por consulta (pesos)</label>
                  <input
                    id={`${id}-precio`}
                    inputMode="numeric"
                    placeholder="Ej.: 900"
                    className={WIZARD_INPUT}
                    value={formatearEntradaPesos(campos.precio)}
                    aria-invalid={!!errores.precio}
                    onChange={(e) => set({ precio: soloDigitos(e.target.value) })}
                  />
                  {errores.precio ? (
                    <span role="alert" className={ERROR_CLS}>{errores.precio}</span>
                  ) : (
                    <span className={AYUDA_CLS}>
                      {preciosActuales?.pactado != null
                        ? "Precio pactado con este cliente."
                        : preciosActuales
                          ? "Aún no hay precio pactado con este cliente: el que escribas quedará como su precio pactado."
                          : "El precio que pactaste con este cliente."}
                    </span>
                  )}
                </div>
              </div>
              {preciosActuales?.costoBase != null && precio > 0 && precio < preciosActuales.costoBase ? (
                <div className="mt-4">
                  <InlineAlert tone="warning" title="Precio por debajo del costo">
                    El costo de este servicio es {formatearPesos(preciosActuales.costoBase)} por consulta. Con este precio, cada consulta deja pérdida. Puedes guardarlo igual.
                  </InlineAlert>
                </div>
              ) : null}
              {preciosActuales?.pactado != null && precio > 0 && precio !== preciosActuales.pactado ? (
                <div className="mt-4">
                  <InlineAlert tone="info" title="Distinto del precio pactado">
                    Este cliente tiene pactado {formatearPesos(preciosActuales.pactado)}. Este precio solo aplica a esta habilitación.
                  </InlineAlert>
                </div>
              ) : null}
            </Paso>

            <Paso numero={4} pregunta="¿Hasta cuándo y quién recibe los avisos?" ayuda="Los avisos llegan cuando el cliente usa el 80 % del cupo y cuando se agota.">
              <div className="grid gap-4 sm:grid-cols-2">
                <div className="flex flex-col gap-1.5">
                  <label htmlFor={`${id}-inicio`} className={WIZARD_LABEL}>Empieza el</label>
                  <input id={`${id}-inicio`} type="date" className={WIZARD_INPUT} value={campos.inicio} onChange={(e) => set({ inicio: e.target.value })} />
                  <span className={AYUDA_CLS}>Si lo dejas vacío, empieza hoy.</span>
                </div>
                <div className="flex flex-col gap-1.5">
                  <label htmlFor={`${id}-fin`} className={WIZARD_LABEL}>Vence el (opcional)</label>
                  <input
                    id={`${id}-fin`}
                    type="date"
                    className={WIZARD_INPUT}
                    value={campos.fin}
                    aria-invalid={!!errores.fin}
                    onChange={(e) => set({ fin: e.target.value })}
                  />
                  {errores.fin ? <span role="alert" className={ERROR_CLS}>{errores.fin}</span> : <span className={AYUDA_CLS}>Vacío significa que no vence.</span>}
                </div>
              </div>
              <div className="flex flex-col gap-1.5">
                <label htmlFor={`${id}-correo`} className={WIZARD_LABEL}>Correo para los avisos (opcional)</label>
                <input
                  id={`${id}-correo`}
                  type="email"
                  autoComplete="off"
                  placeholder="operaciones@empresa.com"
                  className={WIZARD_INPUT}
                  value={campos.correo}
                  aria-invalid={!!errores.correo}
                  onChange={(e) => set({ correo: e.target.value })}
                />
                {errores.correo ? <span role="alert" className={ERROR_CLS}>{errores.correo}</span> : <span className={AYUDA_CLS}>Se suma a los avisos de la plantilla.</span>}
              </div>
            </Paso>

            <Paso numero={5} pregunta="¿Tiene econtrato? (opcional)" ayuda="Puedes agregarlo después en Clientes habilitados > Acciones > Agregar econtrato.">
              {enviando && econtrato ? (
                <VehicleLoader label="Subiendo el econtrato…" />
              ) : (
                <ZonaArrastre
                  etiqueta="Econtrato en PDF"
                  aceptar={ECONTRATO_EXTENSIONES}
                  maxBytes={ECONTRATO_MAX_BYTES}
                  ayuda={ECONTRATO_AYUDA}
                  archivo={econtrato}
                  onArchivo={elegirEcontrato}
                  error={errorEcontrato}
                />
              )}
            </Paso>

            <div className="flex flex-wrap items-center gap-3">
              <Button type="submit" variant="primary" cargando={enviando} disabled={enviando}>
                Habilitar al cliente
              </Button>
              <Link href="/habilitaciones" className="text-sm font-semibold text-[color:var(--di-action)] hover:underline">
                Cancelar
              </Link>
            </div>
          </form>

          <ResumenHabilitacion
            cliente={nombreElegido}
            servicio={servicios.find((s) => s.codigo === campos.servicio)?.nombre ?? ""}
            cupo={cupo > 0 ? cupo : null}
            precio={precio > 0 ? precio : null}
            valorCupo={valorCupo}
            vigencia={resumenVigencia}
            econtrato={econtrato?.name ?? null}
          />
        </div>
      </UiStateBoundary>
    </section>
  );
}

function formatearFecha(iso: string): string {
  const [a, m, d] = iso.slice(0, 10).split("-");
  return a && m && d ? `${d}/${m}/${a}` : iso;
}

/** Lo que el cliente recibirá, en una frase, mientras el administrador llena el formulario. */
function ResumenHabilitacion({
  cliente,
  servicio,
  cupo,
  precio,
  valorCupo,
  vigencia,
  econtrato,
}: {
  cliente: string;
  servicio: string;
  cupo: number | null;
  precio: number | null;
  valorCupo: number | null;
  vigencia: string;
  econtrato: string | null;
}) {
  const frase = useMemo(() => {
    if (!cupo || !precio) return "Escribe cuántas consultas incluye y el precio para ver el resultado.";
    return `${cliente || "La compañía"} podrá hacer ${formatearNumero(cupo)} consultas de ${servicio || "el servicio elegido"}, a ${formatearPesos(precio)} cada una.`;
  }, [cupo, precio, cliente, servicio]);
  return (
    <aside aria-labelledby="resumen-habilitacion" className="flex min-w-0 flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-white p-4 lg:sticky lg:top-4 lg:self-start">
      <h2 id="resumen-habilitacion" className="text-sm font-bold text-[color:var(--di-text-primary)]">
        Así quedará
      </h2>
      <p className="text-sm text-[color:var(--di-text-primary)]">{frase}</p>
      <dl className="flex flex-col gap-2 rounded-[9px] bg-[var(--di-surface-sunken)] p-3 text-sm">
        <div className="flex justify-between gap-2">
          <dt className="text-[color:var(--di-text-secondary)]">Cupo</dt>
          <dd className="font-semibold">{cupo ? leyendaCupo(cupo, cupo) : "—"}</dd>
        </div>
        <div className="flex justify-between gap-2">
          <dt className="text-[color:var(--di-text-secondary)]">Valor del cupo</dt>
          <dd className="font-semibold">{valorCupo ? formatearPesos(valorCupo) : "—"}</dd>
        </div>
        <div className="flex justify-between gap-2">
          <dt className="text-[color:var(--di-text-secondary)]">Vigencia</dt>
          <dd className="text-right font-semibold">{vigencia}</dd>
        </div>
        <div className="flex justify-between gap-2">
          <dt className="text-[color:var(--di-text-secondary)]">Econtrato</dt>
          <dd className="min-w-0 break-all text-right font-semibold">{econtrato ?? "Sin econtrato"}</dd>
        </div>
      </dl>
      <p className={AYUDA_CLS}>Valor del cupo = consultas × precio por consulta.</p>
    </aside>
  );
}
