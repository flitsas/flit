"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useId, useMemo, useState, type ReactNode } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { PasosHorizontal, type PasoHorizontal } from "@flit/ui/PasosHorizontal";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { catalogo as catalogoPorDefecto } from "@/lib/catalogo/muestra";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import { BORRADOR_VACIO, type BorradorServicio, type MetodoHttp } from "@/lib/catalogo/tipos";
import { PASOS, validarPaso, validarTodo, type ErroresPaso } from "@/lib/catalogo/validacion";
import { WIZARD_INPUT, WIZARD_LABEL } from "./wizard-field-styles";

const METODOS: MetodoHttp[] = ["GET", "POST"];
const ERROR_CLS = "text-xs font-medium text-flit-alert";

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

function ErrorDeSelector({ error }: { error?: string }) {
  return error ? (
    <span role="alert" className={ERROR_CLS}>
      {error}
    </span>
  ) : null;
}

/** Wizard de alta de un servicio del catálogo en 5 pasos. Un paso incompleto no avanza y marca los campos. */
export function WizardServicio({ repo = catalogoPorDefecto }: { repo?: CatalogoRepositorio }) {
  const router = useRouter();
  const base = useId();
  const [paso, setPaso] = useState(0);
  const [borrador, setBorrador] = useState<BorradorServicio>(BORRADOR_VACIO);
  const [errores, setErrores] = useState<ErroresPaso>({});
  const [categorias, setCategorias] = useState<string[]>([]);
  const [proveedores, setProveedores] = useState<string[]>([]);
  const [publicando, setPublicando] = useState(false);
  const [falloPublicar, setFalloPublicar] = useState(false);
  const [publicado, setPublicado] = useState<string | null>(null);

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

  const opcionesCategoria = useMemo(() => categorias.map((c) => ({ value: c, label: c })), [categorias]);
  const opcionesProveedor = useMemo(() => proveedores.map((c) => ({ value: c, label: c })), [proveedores]);
  const opcionesMetodo = useMemo(() => METODOS.map((m) => ({ value: m, label: m })), []);

  const cambiar = <K extends keyof BorradorServicio>(k: K, v: BorradorServicio[K]) => {
    setBorrador((b) => ({ ...b, [k]: v }));
    setErrores((e) => ({ ...e, [k]: undefined }));
  };

  const avanzar = () => {
    const e = validarPaso(paso, borrador);
    setErrores(e);
    if (Object.keys(e).length === 0) setPaso((p) => p + 1);
  };
  const retroceder = () => {
    setErrores({});
    setPaso((p) => Math.max(0, p - 1));
  };

  const publicar = async () => {
    const pasoConError = validarTodo(borrador);
    if (pasoConError !== null) {
      setErrores(validarPaso(pasoConError, borrador));
      setPaso(pasoConError);
      return;
    }
    setPublicando(true);
    setFalloPublicar(false);
    try {
      const nuevo = await repo.publicar(borrador);
      setPublicado(nuevo.nombre);
    } catch {
      setFalloPublicar(true);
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

  return (
    <section aria-labelledby="titulo-nuevo-servicio" className="flex flex-col gap-4">
      <CabeceraModulo
        as="section"
        tituloId="titulo-nuevo-servicio"
        aria-labelledby="titulo-nuevo-servicio"
        titulo="Nuevo servicio"
        descripcion="Registra un servicio en el catálogo en cinco pasos"
        icono="integraciones"
      />

      <PasosHorizontal pasos={pasos} ariaLabel="Pasos del alta de servicio" />

      <form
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
        {falloPublicar ? (
          <InlineAlert tone="error" title="No se pudo publicar">
            Intenta de nuevo en unos segundos.
          </InlineAlert>
        ) : null}

        {paso === 0 && (
          <>
            <Campo id={id("nombre")} etiqueta="Nombre del servicio" error={errores.nombre}>
              <input id={id("nombre")} className={WIZARD_INPUT} value={borrador.nombre} onChange={(e) => cambiar("nombre", e.target.value)} {...atributos("nombre")} />
            </Campo>
            <div>
              <SearchableSelect label="Categoría" options={opcionesCategoria} value={borrador.categoria} onChange={(v) => cambiar("categoria", v)} id={id("categoria")} />
              <ErrorDeSelector error={errores.categoria} />
            </div>
            <Campo id={id("descripcion")} etiqueta="Descripción (opcional)">
              <textarea id={id("descripcion")} rows={3} className={WIZARD_INPUT} value={borrador.descripcion} onChange={(e) => cambiar("descripcion", e.target.value)} />
            </Campo>
          </>
        )}

        {paso === 1 && (
          <>
            <div>
              <SearchableSelect label="Proveedor" options={opcionesProveedor} value={borrador.proveedor} onChange={(v) => cambiar("proveedor", v)} id={id("proveedor")} />
              <ErrorDeSelector error={errores.proveedor} />
            </div>
            <Campo id={id("credencial")} etiqueta="Credencial del proveedor" error={errores.credencial}>
              <input
                id={id("credencial")}
                type="password"
                autoComplete="new-password"
                className={WIZARD_INPUT}
                value={borrador.credencial}
                onChange={(e) => cambiar("credencial", e.target.value)}
                {...atributos("credencial")}
              />
            </Campo>
          </>
        )}

        {paso === 2 && (
          <>
            <Campo id={id("url")} etiqueta="URL del endpoint" error={errores.url}>
              <input id={id("url")} inputMode="url" placeholder="https://" className={WIZARD_INPUT} value={borrador.url} onChange={(e) => cambiar("url", e.target.value)} {...atributos("url")} />
            </Campo>
            <div>
              <SearchableSelect label="Método" options={opcionesMetodo} value={borrador.metodo} onChange={(v) => cambiar("metodo", v as MetodoHttp | "")} id={id("metodo")} />
              <ErrorDeSelector error={errores.metodo} />
            </div>
          </>
        )}

        {paso === 3 && (
          <div className="grid gap-4 sm:grid-cols-2">
            <Campo id={id("campoOrigen")} etiqueta="Campo del proveedor" error={errores.campoOrigen}>
              <input id={id("campoOrigen")} className={WIZARD_INPUT} value={borrador.campoOrigen} onChange={(e) => cambiar("campoOrigen", e.target.value)} {...atributos("campoOrigen")} />
            </Campo>
            <Campo id={id("campoDestino")} etiqueta="Campo en IRUC" error={errores.campoDestino}>
              <input id={id("campoDestino")} className={WIZARD_INPUT} value={borrador.campoDestino} onChange={(e) => cambiar("campoDestino", e.target.value)} {...atributos("campoDestino")} />
            </Campo>
          </div>
        )}

        {paso === 4 && (
          <dl className="grid gap-3 sm:grid-cols-2">
            {[
              ["Nombre", borrador.nombre],
              ["Categoría", borrador.categoria],
              ["Proveedor", borrador.proveedor],
              // Nunca se muestra el valor de la credencial.
              ["Credencial", "Configurada"],
              ["Endpoint", `${borrador.metodo} ${borrador.url}`],
              ["Mapeo", `${borrador.campoOrigen} → ${borrador.campoDestino}`],
            ].map(([k, v]) => (
              <div key={k}>
                <dt className={WIZARD_LABEL}>{k}</dt>
                <dd className="break-all text-sm">{v}</dd>
              </div>
            ))}
          </dl>
        )}

        <div className="flex flex-wrap items-center justify-between gap-3 pt-2">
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
            <Button onClick={publicar} cargando={publicando}>
              Confirmar y publicar
            </Button>
          )}
        </div>
      </form>

      <Modal
        open={publicado !== null}
        onClose={irAlCatalogo}
        title="Servicio publicado"
        icono="check"
        description={`«${publicado ?? ""}» quedó en el catálogo en estado Prueba.`}
        footer={<Button onClick={irAlCatalogo}>Ir al catálogo</Button>}
      >
        <p className="text-sm">Ya puedes verlo en el listado del catálogo.</p>
      </Modal>
    </section>
  );
}
