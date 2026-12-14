"use client";

import { useEffect, useId, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { AYUDA_CLS, BOTON_REINTENTAR_CLS, CAMPO_CLS, ETIQUETA_CLS, MARCA_CLS, OPCION_CLS, TARJETA_CLS } from "@/components/configuracion/estilos";
import {
  ERRORES_CONTACTOS,
  campoConError,
  departamentosEnConflicto,
  actualizarContactoImpuesto as actualizarContacto,
  coberturaContactosImpuesto,
  crearContactoImpuesto as crearContacto,
  eliminarContactoImpuesto,
  listarContactosImpuesto,
  type CoberturaContactosImpuesto as CoberturaContactos,
  type ContactoImpuesto as ContactoLiquidacion,
  type CampoContacto,
  type ContactoImpuestoEntrada as ContactoEntrada,
} from "@/lib/contactosImpuesto";
import { ApiError } from "@/lib/api";
import { DEPARTAMENTOS_DANE, nombreDepartamentoDane } from "@/lib/departamentosDane";
import { mensajeErrorFijo } from "@/lib/errores";

const ERROR_CLS = "text-xs font-medium text-[var(--badge-danger-fg)]";
const formatoCifra = (n: number) => new Intl.NumberFormat("es-CO").format(n);

export const REGLA_CONTACTO = "Estos datos se usan solo cuando el RUNT no los trae";

type Aviso = { tono: "success" | "error"; texto: string };

type Carga = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; contactos: ContactoLiquidacion[]; cobertura: CoberturaContactos };

/** Texto de la cobertura (D6, 4d): «7 de 32 departamentos con contacto; 20 usan el contacto general». */
export function textoCobertura(c: CoberturaContactos): string {
  const base = `${formatoCifra(c.conContacto)} de ${formatoCifra(c.totalDepartamentos)} departamentos con contacto`;
  return c.usanGeneral > 0 ? `${base}; ${formatoCifra(c.usanGeneral)} usan el contacto general` : base;
}

/** «Antioquia», «Antioquia y Atlántico», «Antioquia, Atlántico y Bolívar». */
const unir = (nombres: string[]) => (nombres.length > 1 ? `${nombres.slice(0, -1).join(", ")} y ${nombres[nombres.length - 1]}` : (nombres[0] ?? ""));

/**
 * 409 DEPARTAMENTO_YA_CONFIGURADO (ErrorContactosImpuesto.departamentos, Diagnóstico 1.10.0): nombra los departamentos en
 * conflicto con la cobertura («Antioquia ya tiene…», «Antioquia y Atlántico ya tienen…»), como en Impuestos. Sin lista, y en
 * el resto de códigos, el texto fijo del catálogo.
 */
function textoError(e: unknown, cobertura: CoberturaContactos | null): string {
  const codigos = departamentosEnConflicto(e);
  if (codigos.length > 0) {
    const nombres = codigos.map((c) => cobertura?.departamentos.find((d) => d.codigo === c)?.nombre || c);
    return `${unir(nombres)} ${nombres.length === 1 ? "ya tiene" : "ya tienen"} un contacto configurado`;
  }
  return mensajeErrorFijo(e, "No se guardó el contacto. Revisa tu conexión e intenta de nuevo.", ERRORES_CONTACTOS);
}

const esNoEncontrado = (e: unknown) => e instanceof ApiError && e.status === 404;

/**
 * D7 (D8=a): Configuración › Contactos de impuesto en Diagnóstico, con el mismo comportamiento que Configuración ›
 * Contactos de Impuestos (D6; copia local por la independencia entre productos). Una tarjeta por contacto con su nombre, sus datos y los departamentos a los
 * que aplica; «Agregar contacto» abre una tarjeta nueva. Un departamento ya usado por otro contacto aparece deshabilitado
 * con «Usado por: X», y solo un contacto puede ser «Todos los departamentos (por defecto)». La unicidad la vuelve a exigir
 * el servidor (409). Arriba, la regla D7=b y la cobertura. Sin diagnostico.configuracion.editar: solo lectura.
 */
export function PestanaContactosImpuesto({ puedeEditar }: { puedeEditar: boolean }) {
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [vuelta, setVuelta] = useState(0);
  const [editando, setEditando] = useState<string | "nuevo" | null>(null);
  const [aviso, setAviso] = useState<Aviso | null>(null);

  useEffect(() => {
    const control = new AbortController();
    Promise.all([listarContactosImpuesto(control.signal), coberturaContactosImpuesto(control.signal)]).then(
      ([contactos, cobertura]) => {
        if (control.signal.aborted) return;
        // Una respuesta sin la forma del contrato (p. ej. un backend 1.3.x) es un error, no una lista vacía.
        if (!Array.isArray(contactos) || !Array.isArray(cobertura?.departamentos))
          setCarga({ tipo: "error", texto: "Los contactos por departamento aún no están disponibles para esta compañía." });
        else setCarga({ tipo: "listo", contactos, cobertura });
      },
      (e: unknown) => {
        if (!control.signal.aborted) setCarga({ tipo: "error", texto: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.", ERRORES_CONTACTOS) });
      },
    );
    return () => control.abort();
  }, [vuelta]);

  const recargar = () => setVuelta((n) => n + 1);

  if (carga.tipo === "cargando") return <VehicleLoader label="Cargando los contactos…" />;
  if (carga.tipo === "error")
    return (
      <InlineAlert
        tone="error"
        title="No se pudieron cargar los contactos"
        action={
          <button
            type="button"
            className={BOTON_REINTENTAR_CLS}
            onClick={() => {
              setCarga({ tipo: "cargando" });
              recargar();
            }}
          >
            Reintentar
          </button>
        }
      >
        {carga.texto}
      </InlineAlert>
    );

  const { contactos, cobertura } = carga;
  const general = contactos.find((c) => c.aplicaTodos) ?? null;
  const formulario = (actual: ContactoLiquidacion | null) => (
    <FormularioContacto
      key={actual?.id ?? "nuevo"}
      actual={actual}
      cobertura={cobertura}
      general={general}
      onCancelar={() => setEditando(null)}
      onGuardado={(nombre) => {
        setEditando(null);
        setAviso({ tono: "success", texto: `Contacto «${nombre}» guardado.` });
        recargar();
      }}
      onNoEncontrado={() => {
        // 404 CONTACTO_NO_ENCONTRADO: otro usuario lo borró; se cierra el formulario y se recarga la lista.
        setEditando(null);
        setAviso({ tono: "error", texto: ERRORES_CONTACTOS.CONTACTO_NO_ENCONTRADO });
        recargar();
      }}
    />
  );

  return (
    <div className="flex flex-col gap-4">
      <InlineAlert tone="info" vivo={false}>
        {REGLA_CONTACTO}
      </InlineAlert>
      <p className="text-sm font-semibold text-flit-primary">{textoCobertura(cobertura)}</p>
      <div role="status" aria-live="polite" aria-atomic="true">
        {aviso ? (
          <InlineAlert tone={aviso.tono} vivo={false}>
            {aviso.texto}
          </InlineAlert>
        ) : null}
      </div>
      {contactos.length === 0 && editando !== "nuevo" ? (
        <EstadoVacio nivelTitulo={3} titulo="Aún no hay contactos" mensaje="Agrega uno para completar la dirección, el departamento, el correo, el teléfono o el celular que el RUNT no trae." />
      ) : null}
      <div className="grid gap-4 lg:grid-cols-2">
        {contactos.map((c) =>
          editando === c.id ? (
            formulario(c)
          ) : (
            <TarjetaContacto
              key={c.id}
              contacto={c}
              cobertura={cobertura}
              acciones={
                puedeEditar ? (
                  <>
                    <Button variant="secondary" size="sm" onClick={() => setEditando(c.id)}>
                      Editar
                    </Button>
                    <Button
                      variant="ghost"
                      size="sm"
                      onClick={() =>
                        void eliminarContactoImpuesto(c.id).then(
                          () => {
                            setAviso({ tono: "success", texto: `Contacto «${c.nombre}» eliminado.` });
                            recargar();
                          },
                          (e: unknown) => {
                            setAviso({ tono: "error", texto: textoError(e, cobertura) });
                            if (esNoEncontrado(e)) recargar();
                          },
                        )
                      }
                    >
                      Eliminar
                    </Button>
                  </>
                ) : null
              }
            />
          ),
        )}
        {editando === "nuevo" ? formulario(null) : null}
      </div>
      {puedeEditar && editando === null ? (
        <div>
          <Button size="sm" onClick={() => setEditando("nuevo")}>
            Agregar contacto
          </Button>
        </div>
      ) : null}
    </div>
  );
}

function TarjetaContacto({ contacto: c, cobertura, acciones }: { contacto: ContactoLiquidacion; cobertura: CoberturaContactos; acciones: ReactNode }) {
  const id = useId();
  const nombres = c.departamentos.map((d) => cobertura.departamentos.find((x) => x.codigo === d)?.nombre ?? d);
  return (
    <section role="group" aria-label={`Contacto ${c.nombre}`} aria-describedby={`${id}-deptos`} className={`${TARJETA_CLS} flex flex-col gap-2`}>
      <h3 className="text-base font-semibold text-flit-primary">{c.nombre}</h3>
      <p id={`${id}-deptos`} className={AYUDA_CLS}>
        {c.aplicaTodos ? "Todos los departamentos (por defecto)" : nombres.join(", ") || "Sin departamentos"}
      </p>
      <dl className="grid grid-cols-[6rem_1fr] gap-x-3 gap-y-1 text-sm">
        <dt className="text-muted-foreground">Dirección</dt>
        <dd>{c.direccion || "Sin dato"}</dd>
        <dt className="text-muted-foreground">Departamento</dt>
        <dd>{nombreDepartamentoDane(c.departamentoDireccion) || c.departamentoDireccion || "Sin dato"}</dd>
        <dt className="text-muted-foreground">Correo</dt>
        <dd className="break-all">{c.correo || "Sin dato"}</dd>
        <dt className="text-muted-foreground">Teléfono</dt>
        <dd>{c.telefono || "Sin dato"}</dd>
        <dt className="text-muted-foreground">Celular</dt>
        <dd>{c.celular || "Sin dato"}</dd>
      </dl>
      {acciones ? <div className="flex gap-2">{acciones}</div> : null}
    </section>
  );
}

function FormularioContacto({
  actual,
  cobertura,
  general,
  onCancelar,
  onGuardado,
  onNoEncontrado,
}: {
  actual: ContactoLiquidacion | null;
  cobertura: CoberturaContactos;
  general: ContactoLiquidacion | null;
  onCancelar: () => void;
  onGuardado: (nombre: string) => void;
  onNoEncontrado: () => void;
}) {
  const id = useId();
  const [entrada, setEntrada] = useState<ContactoEntrada>({
    nombre: actual?.nombre ?? "",
    aplicaTodos: actual?.aplicaTodos ?? false,
    departamentos: actual?.departamentos ?? [],
    direccion: actual?.direccion ?? "",
    departamentoDireccion: actual?.departamentoDireccion ?? "",
    correo: actual?.correo ?? "",
    telefono: actual?.telefono ?? "",
    celular: actual?.celular ?? "",
  });
  const [error, setError] = useState<string | null>(null);
  // 422 con `campo` o regla del cliente (teléfono, celular): el campo queda marcado (aria-invalid) y descrito por el error hasta el siguiente intento.
  const [campoInvalido, setCampoInvalido] = useState<CampoContacto | null>(null);
  const idError = `${id}-error`;
  const [guardando, setGuardando] = useState(false);
  const titulo = actual ? `Editar ${actual.nombre}` : "Nuevo contacto";
  const otroGeneral = general && general.id !== actual?.id ? general : null;
  const cambiar = (c: Partial<ContactoEntrada>) => setEntrada((e) => ({ ...e, ...c }));

  async function guardar(ev: FormEvent) {
    ev.preventDefault();
    if (guardando) return;
    const limpio: ContactoEntrada = {
      ...entrada,
      nombre: entrada.nombre.trim(),
      direccion: entrada.direccion?.trim() || null,
      departamentoDireccion: entrada.departamentoDireccion || null,
      correo: entrada.correo?.trim() || null,
      telefono: entrada.telefono?.trim() || null,
      celular: entrada.celular?.trim() || null,
      departamentos: entrada.aplicaTodos ? [] : entrada.departamentos,
    };
    setCampoInvalido(null);
    const invalido = (campo: CampoContacto, texto: string) => {
      setCampoInvalido(campo);
      setError(texto);
    };
    if (!limpio.nombre) return setError("Escribe el nombre del contacto.");
    if (!limpio.direccion && !limpio.correo && !limpio.telefono && !limpio.celular)
      return setError("Escribe al menos la dirección, el correo, el teléfono o el celular.");
    // Diagnóstico 1.12.0: teléfono ^[0-9]{7}$ y celular ^[0-9]{1,10}$ (el servidor lo vuelve a exigir con 422).
    if (limpio.telefono && !/^[0-9]{7}$/.test(limpio.telefono)) return invalido("telefono", ERRORES_CONTACTOS.TELEFONO_INVALIDO);
    if (limpio.celular && !/^[0-9]{1,10}$/.test(limpio.celular)) return invalido("celular", ERRORES_CONTACTOS.CELULAR_INVALIDO);
    if (!limpio.aplicaTodos && limpio.departamentos.length === 0) return setError("Elige al menos un departamento o «Todos los departamentos».");
    setError(null);
    setGuardando(true);
    try {
      if (actual) await actualizarContacto(actual.id, limpio);
      else await crearContacto(limpio);
      onGuardado(limpio.nombre);
    } catch (e) {
      if (esNoEncontrado(e)) return onNoEncontrado();
      setCampoInvalido(campoConError(e));
      setError(textoError(e, cobertura));
    } finally {
      setGuardando(false);
    }
  }

  // aria-describedby: la ayuda fija del campo (si tiene) y el error cuando ese campo es el inválido.
  const describir = (clave: CampoContacto, ayuda?: string) =>
    [ayuda, campoInvalido === clave && error ? idError : undefined].filter(Boolean).join(" ") || undefined;

  /** Teléfono (7) y celular (10): solo dígitos, se filtra al escribir y se corta en el máximo. */
  const LIMITES = { telefono: { max: 7, ayuda: "7 dígitos" }, celular: { max: 10, ayuda: "Máximo 10 dígitos" } } as const;

  const campo = (clave: "nombre" | "direccion" | "correo" | "telefono" | "celular", etiqueta: string, tipo = "text") => {
    const numerico = clave === "telefono" || clave === "celular" ? LIMITES[clave] : null;
    const idAyuda = numerico ? `${id}-${clave}-ayuda` : undefined;
    return (
      <div className="flex flex-col gap-1">
        <label htmlFor={`${id}-${clave}`} className={ETIQUETA_CLS}>
          {etiqueta}
        </label>
        <input
          id={`${id}-${clave}`}
          type={tipo}
          inputMode={numerico ? "numeric" : undefined}
          value={entrada[clave] ?? ""}
          onChange={(e) => cambiar({ [clave]: numerico ? e.target.value.replace(/\D/g, "").slice(0, numerico.max) : e.target.value })}
          disabled={guardando}
          maxLength={numerico ? numerico.max : clave === "nombre" ? 80 : clave === "correo" ? 254 : 200}
          aria-invalid={campoInvalido === clave ? true : undefined}
          aria-describedby={describir(clave, idAyuda)}
          className={CAMPO_CLS}
          autoComplete="off"
        />
        {numerico ? (
          <span id={idAyuda} className={AYUDA_CLS}>
            {numerico.ayuda}
          </span>
        ) : null}
      </div>
    );
  };

  return (
    <form role="group" aria-label={titulo} noValidate onSubmit={(ev) => void guardar(ev)} className={`${TARJETA_CLS} flex flex-col gap-3 lg:col-span-2`}>
      <h3 className="text-base font-semibold text-flit-primary">{titulo}</h3>
      <div className="grid gap-3 md:grid-cols-2">
        {campo("nombre", "Nombre del contacto")}
        {campo("direccion", "Dirección")}
        <div className="flex flex-col gap-1">
          <label htmlFor={`${id}-departamentoDireccion`} className={ETIQUETA_CLS}>
            Departamento de la dirección
          </label>
          <select
            id={`${id}-departamentoDireccion`}
            value={entrada.departamentoDireccion ?? ""}
            onChange={(e) => cambiar({ departamentoDireccion: e.target.value })}
            disabled={guardando}
            aria-invalid={campoInvalido === "departamentoDireccion" ? true : undefined}
            aria-describedby={describir("departamentoDireccion")}
            className={CAMPO_CLS}
          >
            <option value="">Selecciona el departamento</option>
            {DEPARTAMENTOS_DANE.map((d) => (
              <option key={d.codigo} value={d.codigo}>
                {d.nombre}
              </option>
            ))}
          </select>
        </div>
        {campo("correo", "Correo", "email")}
        {campo("telefono", "Teléfono", "tel")}
        {campo("celular", "Celular", "tel")}
      </div>
      <label className={`${OPCION_CLS} w-fit`}>
        <input
          type="checkbox"
          className={MARCA_CLS}
          checked={entrada.aplicaTodos}
          disabled={guardando || Boolean(otroGeneral)}
          onChange={(e) => cambiar({ aplicaTodos: e.target.checked })}
        />
        Todos los departamentos (por defecto)
        {otroGeneral ? <span className={AYUDA_CLS}>{`Usado por: ${otroGeneral.nombre}`}</span> : null}
      </label>
      {!entrada.aplicaTodos ? (
        <fieldset className="flex flex-col gap-2" aria-describedby={campoInvalido === "departamentos" && error ? idError : undefined}>
          <legend className={ETIQUETA_CLS}>Departamentos</legend>
          <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
            {cobertura.departamentos.map((d) => {
              // La cobertura pone el contacto general en los departamentos sin contacto propio: esos siguen libres.
              const usadoPorOtro = d.contactoId && d.contactoId !== actual?.id && d.contactoId !== general?.id ? d.contactoNombre : null;
              const marcado = entrada.departamentos.includes(d.codigo);
              return (
                <label key={d.codigo} className={OPCION_CLS}>
                  <input
                    type="checkbox"
                    className={MARCA_CLS}
                    checked={marcado}
                    disabled={guardando || Boolean(usadoPorOtro)}
                    aria-describedby={usadoPorOtro ? `${id}-usado-${d.codigo}` : undefined}
                    onChange={(e) =>
                      cambiar({ departamentos: e.target.checked ? [...entrada.departamentos, d.codigo] : entrada.departamentos.filter((x) => x !== d.codigo) })
                    }
                  />
                  <span className="flex flex-col">
                    {d.nombre}
                    {usadoPorOtro ? (
                      <span id={`${id}-usado-${d.codigo}`} className={AYUDA_CLS}>
                        {`Usado por: ${usadoPorOtro}`}
                      </span>
                    ) : null}
                  </span>
                </label>
              );
            })}
          </div>
        </fieldset>
      ) : null}
      {error ? (
        <p id={idError} role="alert" className={ERROR_CLS}>
          {error}
        </p>
      ) : null}
      <div className="flex justify-end gap-2">
        <Button variant="secondary" size="sm" onClick={onCancelar} disabled={guardando}>
          Cancelar
        </Button>
        <Button type="submit" size="sm" cargando={guardando}>
          Guardar contacto
        </Button>
      </div>
    </form>
  );
}
