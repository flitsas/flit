"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { VehicleLoader } from "@flit/ui/Loader";
import { PasosHorizontal, type PasoHorizontal } from "@flit/ui/PasosHorizontal";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { ApiError } from "@/lib/api";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/api";
import { camposElegibles, datosElegidos } from "@/lib/catalogo/campos";
import { categoriaCanonica } from "@/lib/catalogo/categorias";
import { codigoDesdeNombre } from "@/lib/catalogo/codigo";
import { claveConfiguracion, conexionDelBorrador, contratoTeorico, type ContratoServicio, type PruebaContrato } from "@/lib/catalogo/contrato";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import { BORRADOR_VACIO, PROVEEDOR_NUEVO, requiereLlave, type BorradorServicio, type MetodoHttp, type ServicioCatalogo, type TipoAutenticacion } from "@/lib/catalogo/tipos";
import { PASOS, validarPaso, validarTodo, type ErroresPaso } from "@/lib/catalogo/validacion";
import { ContratoServicio as VistaContrato } from "./ContratoServicio";
import { DatosVisibles } from "./DatosVisibles";
import { ParametrosConsulta } from "./ParametrosConsulta";
import { WIZARD_INPUT, WIZARD_LABEL } from "./wizard-field-styles";
import { ClaveProveedorActual, ProveedorNuevoCampos } from "./ProveedorNuevoCampos";
import { PruebaServicio } from "./PruebaServicio";
import { usePruebaContrato } from "./usePruebaContrato";

const ERROR_CLS = "text-xs font-medium text-flit-alert";
const METODOS: MetodoHttp[] = ["GET", "POST"];

function Campo({ id, etiqueta, error, children }: { id: string; etiqueta: string; error?: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className={WIZARD_LABEL}>
        {etiqueta}
      </label>
      {children}
      {error ? (
        <span id={`${id}-error`} role="alert" className={ERROR_CLS}>
          {error}
        </span>
      ) : null}
    </div>
  );
}

type EstadoEditable = "Activo" | "Inactivo";
const ESTADOS_EDITABLES: { value: EstadoEditable; label: string }[] = [
  { value: "Activo", label: "Activo" },
  { value: "Inactivo", label: "Inactivo" },
];

interface Props {
  repo?: CatalogoRepositorio;
  /** «alta» publica un servicio nuevo; «edicion» guarda todos los datos del servicio existente (mismos pasos). */
  modo?: "alta" | "edicion";
  /** Tipo de autenticación del proveedor actual (edición): decide si se puede cambiar su clave. */
  tipoAutenticacionProveedor?: TipoAutenticacion;
  codigo?: string;
  inicial?: BorradorServicio;
  estadoInicial?: EstadoEditable;
  /** Contrato guardado del servicio (edición). Se muestra mientras no cambie la consulta. */
  contratoGuardado?: ContratoServicio;
}

/** Por qué no se puede probar con el proveedor; `undefined` = se puede. */
function motivoSinPrueba(borrador: BorradorServicio): string | undefined {
  if (!/^https:\/\//i.test(borrador.url.trim()))
    return "La prueba solo funciona con direcciones que empiecen por https://. Cámbiela en el paso «Conexión».";
  return undefined;
}

/** Contrato con la respuesta reducida a los datos elegidos, como la verá quien consulta. */
function conRespuestaReal({ contrato, respuestaReal }: PruebaContrato): ContratoServicio {
  if (respuestaReal === undefined) return contrato;
  const { respuestaCorrecta } = contrato.contenido;
  const cuerpo = { ...(respuestaCorrecta.cuerpo as Record<string, unknown>), datos: respuestaReal };
  return { ...contrato, contenido: { ...contrato.contenido, respuestaCorrecta: { ...respuestaCorrecta, cuerpo } } };
}

function conDatosElegidos(contrato: ContratoServicio, borrador: BorradorServicio): ContratoServicio {
  if (borrador.vistaDatos !== "elegidos") return contrato;
  const { respuestaCorrecta } = contrato.contenido;
  const cuerpo = respuestaCorrecta.cuerpo as Record<string, unknown>;
  const datos = datosElegidos(cuerpo?.datos, borrador.mapeo);
  return { ...contrato, contenido: { ...contrato.contenido, respuestaCorrecta: { ...respuestaCorrecta, cuerpo: { ...cuerpo, datos } } } };
}

/** Un servicio ya guardado sin campos muestra toda la respuesta. */
function conVista(inicial: BorradorServicio): BorradorServicio {
  return { ...inicial, vistaDatos: inicial.vistaDatos ?? (inicial.mapeo.length > 0 ? "elegidos" : "todo") };
}

/**
 * Formulario de un servicio del catálogo en 3 pasos: Servicio, Conexión (endpoint, método y parámetros) y Mapeo (datos
 * que muestra IRUC). El alta y la edición usan estos mismos pasos. La credencial no se pide aquí: cada empresa la
 * registra para el proveedor.
 */
export function WizardServicio({ repo = catalogoPorDefecto, modo = "alta", codigo, inicial, estadoInicial = "Activo", tipoAutenticacionProveedor, contratoGuardado }: Props) {
  const router = useRouter();
  const base = useId();
  const edicion = modo === "edicion";
  const [paso, setPaso] = useState(0);
  const [borrador, setBorrador] = useState<BorradorServicio>(() => (edicion && inicial ? conVista(inicial) : (inicial ?? BORRADOR_VACIO)));
  const [estado, setEstado] = useState<EstadoEditable>(estadoInicial);
  const [errores, setErrores] = useState<ErroresPaso>({});
  const [categorias, setCategorias] = useState<string[]>([]);
  const [proveedores, setProveedores] = useState<string[]>([]);
  const [publicando, setPublicando] = useState(false);
  const [errorPublicar, setErrorPublicar] = useState<string | null>(null);
  const [publicado, setPublicado] = useState<ServicioCatalogo | null>(null);

  const clave = claveConfiguracion(borrador);
  const { probando, prueba, fallo, probar, descartar } = usePruebaContrato(repo, clave);
  const codigoContrato = codigo ?? codigoDesdeNombre(borrador.nombre);
  const guardadoVigente = contratoGuardado && inicial && claveConfiguracion(inicial) === clave ? contratoGuardado : undefined;
  const contratoDeLaVista = (): ContratoServicio => {
    if (prueba) return conDatosElegidos(conRespuestaReal(prueba), borrador);
    const mapeo = conexionDelBorrador(borrador).mapeo;
    // Si cambian los datos mostrados sin volver a probar, core-iruc regenera el contrato como teórico: aquí igual.
    if (guardadoVigente && inicial && JSON.stringify(conexionDelBorrador(conVista(inicial)).mapeo) === JSON.stringify(mapeo))
      return guardadoVigente;
    return contratoTeorico(codigoContrato, borrador.parametros, mapeo.map((c) => c.campoIruc));
  };

  const motivo = motivoSinPrueba(borrador);
  const datosListos = borrador.vistaDatos === "todo" || (borrador.vistaDatos === "elegidos" && borrador.mapeo.length > 0);
  // Un solo botón principal: probar mientras no haya prueba ni elección; después, publicar o guardar.
  const probarEsPrincipal = !motivo && !prueba && !datosListos;

  const probarContrato = () => {
    if (!motivo) void probar(codigoContrato, borrador);
  };

  // Los avisos quedan lejos del botón final: se llevan a la vista.
  const formulario = useRef<HTMLFormElement>(null);
  useEffect(() => {
    if (errores.mapeo) formulario.current?.querySelector("[data-error-datos]")?.scrollIntoView?.({ block: "center" });
  }, [errores]);
  useEffect(() => {
    if (errorPublicar) formulario.current?.scrollIntoView?.({ block: "start" });
  }, [errorPublicar]);

  useEffect(() => {
    let vigente = true;
    Promise.all([repo.categorias(), repo.proveedores()])
      .then(([c, p]) => {
        if (!vigente) return;
        setCategorias(c);
        setProveedores(p);
      })
      .catch(() => undefined);
    return () => {
      vigente = false;
    };
  }, [repo]);

  const opcionesProveedor = useMemo(
    () => [{ value: PROVEEDOR_NUEVO, label: "Registrar proveedor nuevo…" }, ...proveedores.map((c) => ({ value: c, label: c }))],
    [proveedores],
  );
  const opcionesMetodo = useMemo(() => METODOS.map((m) => ({ value: m, label: m })), []);

  const cambiar = <K extends keyof BorradorServicio>(k: K, v: BorradorServicio[K]) => {
    setBorrador((b) => ({ ...b, [k]: v }));
    setErrores((e) => ({ ...e, [k]: undefined }));
  };

  const avanzar = () => {
    const e = validarPaso(paso, borrador, tipoAutenticacionProveedor);
    setErrores(e);
    if (Object.keys(e).length === 0) setPaso((p) => p + 1);
  };
  const retroceder = () => {
    setErrores({});
    setPaso((p) => Math.max(0, p - 1));
  };

  const publicar = async () => {
    const pasoConError = validarTodo(borrador, tipoAutenticacionProveedor);
    if (pasoConError !== null) {
      setErrores(validarPaso(pasoConError, borrador, tipoAutenticacionProveedor));
      setPaso(pasoConError);
      return;
    }
    setPublicando(true);
    setErrorPublicar(null);
    try {
      // La categoría se envía con la forma que ya existe en el catálogo, si la hay.
      const categoria = categoriaCanonica(borrador.categoria, categorias);
      const datos = { ...borrador, categoria };
      const guardado = edicion && codigo ? await repo.actualizar(codigo, datos, estado, prueba?.pruebaContrato) : await repo.publicar(datos, prueba?.pruebaContrato);
      setPublicado(guardado);
    } catch (error) {
      const sello = error instanceof ApiError ? error.errores?.pruebaContrato : undefined;
      if (sello) {
        // El comprobante venció o no corresponde: se descarta para que el siguiente guardado no vuelva a fallar.
        descartar();
        setErrorPublicar(`${sello.join(" ")} Pulsa «Probar con el proveedor» otra vez, o ${edicion ? "guarda" : "publica"} sin volver a probar.`);
      } else {
        setErrorPublicar(error instanceof Error && error.message ? error.message : "Intenta de nuevo en unos segundos.");
      }
    } finally {
      setPublicando(false);
    }
  };

  const pasos: PasoHorizontal[] = PASOS.map((etiqueta, i) => ({
    etiqueta,
    estado: i < paso ? "hecho" : i === paso ? "actual" : "pendiente",
  }));
  const hayErrores = Object.values(errores).some(Boolean);
  const id = (campo: string) => `${base}-${campo}`;
  const atributos = (campo: keyof BorradorServicio) => ({
    "aria-invalid": errores[campo] ? (true as const) : undefined,
    "aria-describedby": errores[campo] ? `${id(campo)}-error` : undefined,
  });
  const irAlCatalogo = () => router.push("/catalogo");
  const etiquetaFinal = edicion ? "Guardar cambios" : "Confirmar y publicar";

  return (
    <section aria-labelledby="titulo-nuevo-servicio" className="flex flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-nuevo-servicio"
        aria-labelledby="titulo-nuevo-servicio"
        titulo={edicion ? "Editar servicio" : "Nuevo servicio"}
        descripcion={edicion ? "Cambia los datos del servicio: son los mismos del alta" : "Registra un servicio en el catálogo en tres pasos"}
        icono="integraciones"
      />

      <PasosHorizontal pasos={pasos} ariaLabel="Pasos del alta de servicio" />

      <form
        ref={formulario}
        noValidate
        onSubmit={(e) => e.preventDefault()}
        className="flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4 sm:p-6"
        aria-label={`Paso ${paso + 1} de ${PASOS.length}: ${PASOS[paso]}`}
      >
        {hayErrores ? (
          <InlineAlert tone="error" title="Faltan datos">
            Completa los campos marcados para continuar.
          </InlineAlert>
        ) : null}
        {errorPublicar ? (
          <InlineAlert tone="error" title={edicion ? "No se pudo guardar" : "No se pudo publicar"}>
            {errorPublicar}
          </InlineAlert>
        ) : null}

        {paso === 0 && (
          <>
            <Campo id={id("nombre")} etiqueta="Nombre del servicio" error={errores.nombre}>
              <input id={id("nombre")} className={WIZARD_INPUT} value={borrador.nombre} onChange={(e) => cambiar("nombre", e.target.value)} {...atributos("nombre")} />
            </Campo>
            <Campo id={id("categoria")} etiqueta="Categoría" error={errores.categoria}>
              <input
                id={id("categoria")}
                list={`${base}-categorias`}
                autoComplete="off"
                className={WIZARD_INPUT}
                value={borrador.categoria}
                onChange={(e) => cambiar("categoria", e.target.value)}
                onBlur={() => cambiar("categoria", categoriaCanonica(borrador.categoria, categorias))}
                {...atributos("categoria")}
              />
              <datalist id={`${base}-categorias`}>
                {categorias.map((c) => (
                  <option key={c} value={c} />
                ))}
              </datalist>
              <span className="text-xs text-[color:var(--di-text-tertiary)]">Elige una existente o escribe una nueva.</span>
            </Campo>
            <div className="flex flex-col gap-1.5">
              <span className={WIZARD_LABEL}>Proveedor</span>
              <SearchableSelect label="Proveedor" hideLabel options={opcionesProveedor} value={borrador.proveedor} onChange={(v) => cambiar("proveedor", v)} id={id("proveedor")} />
              {errores.proveedor ? (
                <span role="alert" className={ERROR_CLS}>
                  {errores.proveedor}
                </span>
              ) : null}
            </div>
            {borrador.proveedor === PROVEEDOR_NUEVO ? (
              <ProveedorNuevoCampos value={borrador.proveedorNuevo} onChange={(p) => cambiar("proveedorNuevo", p)} errores={errores} />
            ) : null}
            {edicion && borrador.proveedor === inicial?.proveedor && requiereLlave(tipoAutenticacionProveedor ?? "Ninguna") ? (
              <ClaveProveedorActual
                tipo={tipoAutenticacionProveedor ?? "Bearer"}
                value={borrador.claveProveedor ?? ""}
                onChange={(v) => cambiar("claveProveedor", v)}
                error={errores.claveProveedor}
              />
            ) : null}
            {edicion ? (
              <div className="flex flex-col gap-1.5">
                <span className={WIZARD_LABEL}>Estado</span>
                <SearchableSelect label="Estado" hideLabel options={ESTADOS_EDITABLES} value={estado} onChange={(v) => setEstado(v as EstadoEditable)} id={id("estado")} />
              </div>
            ) : null}
          </>
        )}

        {paso === 1 && (
          <>
            <Campo id={id("url")} etiqueta="Dirección del servicio" error={errores.url}>
              <input
                id={id("url")}
                inputMode="url"
                placeholder="https://api.proveedor.com/consulta"
                className={WIZARD_INPUT}
                value={borrador.url}
                onChange={(e) => cambiar("url", e.target.value)}
                {...atributos("url")}
              />
              <span className="text-xs text-[color:var(--di-text-tertiary)]">Dirección completa a la que se conecta el servicio. Debe empezar por https://.</span>
            </Campo>
            <div>
              <SearchableSelect
                label="Método (GET o POST)"
                options={opcionesMetodo}
                value={borrador.metodo}
                onChange={(v) =>
                  setBorrador((b) => ({
                    ...b,
                    metodo: v as MetodoHttp | "",
                    parametros: b.parametros.map((p) => ({ ...p, ubicacion: v === "POST" ? "cuerpo" : "url" })),
                  }))
                }
                id={id("metodo")}
              />
              <span className="text-xs text-[color:var(--di-text-tertiary)]">Si no sabes cuál es, revisa la documentación del proveedor.</span>
              {errores.metodo ? (
                <span role="alert" className={ERROR_CLS}>
                  {errores.metodo}
                </span>
              ) : null}
            </div>
            <ParametrosConsulta value={borrador.parametros} onChange={(p) => cambiar("parametros", p)} metodo={borrador.metodo} error={errores.parametros} />
          </>
        )}

        {paso === 2 && (
          <>
            <PruebaServicio
              motivoSinPrueba={motivo}
              probando={probando}
              probado={prueba !== null}
              cantidadDatos={prueba?.campos ? camposElegibles(prueba.campos).length : undefined}
              fallo={fallo}
              principal={probarEsPrincipal}
              onProbar={probarContrato}
            />
            <DatosVisibles
              vista={borrador.vistaDatos}
              onVista={(v) => {
                setBorrador((b) => ({ ...b, vistaDatos: v }));
                setErrores((e) => ({ ...e, mapeo: undefined }));
              }}
              mapeo={borrador.mapeo}
              onMapeo={(m) => cambiar("mapeo", m)}
              campos={prueba?.campos}
              error={errores.mapeo}
            />
            <div className="border-t border-[color:var(--di-border)] pt-4">
              <VistaContrato contrato={contratoDeLaVista()} pestanaInicial="respuesta" datosReales={prueba?.respuestaReal !== undefined} />
            </div>
            <TarjetaPlegable titulo="Resumen del servicio">
              <dl className="grid gap-3 sm:grid-cols-2">
                {[
                  ["Nombre", borrador.nombre],
                  ["Categoría", borrador.categoria],
                  ["Proveedor", borrador.proveedor === PROVEEDOR_NUEVO ? `${borrador.proveedorNuevo?.nombre ?? ""} (nuevo)` : borrador.proveedor],
                  ["Dirección del servicio", borrador.url || "—"],
                  ["Método (GET o POST)", borrador.metodo || "—"],
                  ["Datos que se envían", borrador.parametros.map((p) => p.nombre.trim()).filter(Boolean).join(", ") || "Ninguno"],
                  [
                    "Datos que ve el usuario",
                    borrador.vistaDatos === "todo"
                      ? "Toda la respuesta"
                      : borrador.mapeo.map((c) => c.campoIruc.trim()).filter(Boolean).join(", ") || "Sin elegir",
                  ],
                ].map(([k, v]) => (
                  <div key={k} className="min-w-0">
                    <dt className={WIZARD_LABEL}>{k}</dt>
                    <dd className="break-all text-sm">{v}</dd>
                  </div>
                ))}
              </dl>
            </TarjetaPlegable>
          </>
        )}

        <div className="mt-4 flex flex-wrap items-center justify-between gap-3 border-t border-[color:var(--di-border)] pt-4">
          {paso === 0 ? (
            <Link href="/catalogo" className={buttonClass({ variant: "secondary" })}>
              Cancelar
            </Link>
          ) : (
            <Button variant="secondary" onClick={retroceder}>
              Anterior
            </Button>
          )}
          {paso < PASOS.length - 1 ? (
            <Button onClick={avanzar}>Continuar</Button>
          ) : (
            <Button
              variant={probarEsPrincipal ? "secondary" : "primary"}
              onClick={publicando ? undefined : publicar}
              aria-disabled={publicando || undefined}
              aria-busy={publicando || undefined}
              className="aria-disabled:cursor-progress aria-disabled:opacity-60"
            >
              {etiquetaFinal}
            </Button>
          )}
        </div>
        {publicando ? <VehicleLoader label={edicion ? "Guardando…" : "Publicando…"} /> : null}
      </form>

      <Modal
        open={publicado !== null}
        onClose={irAlCatalogo}
        title={edicion ? "Servicio actualizado" : "Servicio publicado"}
        icono="check"
        description={`«${publicado?.nombre ?? ""}» quedó en el catálogo en estado ${publicado?.estado ?? ""}.`}
        footer={<Button onClick={irAlCatalogo}>Ir al catálogo</Button>}
      >
        <p className="text-sm">Ya puedes verlo en el listado del catálogo.</p>
      </Modal>
    </section>
  );
}
