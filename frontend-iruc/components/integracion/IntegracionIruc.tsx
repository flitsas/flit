"use client";

import { useCallback, useEffect, useState, type ReactNode } from "react";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { DataTable, type DataTableColumn } from "@flit/ui/DataTable";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { Modal } from "@flit/ui/Modal";
import { VehicleLoader } from "@flit/ui/Loader";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { Pestanas } from "@flit/ui/Pestanas";
import { AccionesFila } from "@/components/AccionesFila";
import { GuiaIntegracionApi } from "@/components/integracion/GuiaIntegracionApi";
import { GuiaServicioApi } from "@/components/integracion/GuiaServicioApi";
import { PruebaApiFlit } from "@/components/integracion/PruebaApiFlit";
import { ESTADOS_CONSULTABLES } from "@/lib/integracion/guia";
import type { Habilitacion } from "@/lib/habilitaciones/tipos";
import { ToastProvider, useToast } from "@/components/Toast";
import { habilitaciones } from "@/lib/habilitaciones/repositorio";
import { ApiError } from "@/lib/api";
import {
  bloquearIntegracionIruc,
  crearIntegracionIruc,
  desactivarIntegracionIruc,
  desbloquearIntegracionIruc,
  listarIntegracionesIruc,
  rotarSecretoIruc,
  type ClienteIntegracion,
  type SecretoIntegracion,
} from "@/lib/integracion/api";
import { encabezadoFiltrable } from "@/components/tablas/EncabezadoFiltrable";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";

/** core-api marca el bloqueo indefinido con una fecha lejana (9999-12-31); se trata como bloqueo, no como caducidad. */
const DESDE_BLOQUEO_INDEFINIDO = Date.parse("9998-12-30T00:00:00Z");

type EstadoCliente = "activo" | "bloqueado" | "temporal" | "desactivado";

type Confirmacion = { accion: "secreto" | "bloquear" | "desbloquear" | "desactivar"; cliente: ClienteIntegracion } | null;

type Pestana = "clientes" | "servicios";

/** Compañía fija para el admin de IRUC: solo ve y gestiona la suya (solo lectura). */
type CompaniaFija = { id: string; nombre: string } | null;

/** Pantalla de clientes de API de IRUC: cada cliente queda ligado a una compañía con IRUC habilitado. */
export function IntegracionIruc({ superAdmin = true, companiaFija = null }: { superAdmin?: boolean; companiaFija?: CompaniaFija }) {
  return (
    <ToastProvider>
      <PantallaIntegracion superAdmin={superAdmin} companiaFija={companiaFija} />
    </ToastProvider>
  );
}

function PantallaIntegracion({ superAdmin, companiaFija }: { superAdmin: boolean; companiaFija: CompaniaFija }) {
  const avisar = useToast().show;
  const fijaActiva = companiaFija !== null;
  const [compania, setCompania] = useState(companiaFija?.id ?? "");
  const [companias, setCompanias] = useState<{ value: string; label: string }[]>([]);
  const [intento, setIntento] = useState(0);
  const [pestana, setPestana] = useState<Pestana>("clientes");
  const [vista, setVista] = useState<"clientes" | "probar">("clientes");
  const [resultado, setResultado] = useState<{ clave: string; filas: ClienteIntegracion[]; error: boolean }>({ clave: "", filas: [], error: false });
  const [ocupado, setOcupado] = useState<string | null>(null);
  const [creando, setCreando] = useState(false);
  const [nombre, setNombre] = useState("");
  const [proposito, setProposito] = useState("");
  const [prueba, setPrueba] = useState(false);
  const [confirmacion, setConfirmacion] = useState<Confirmacion>(null);
  const [secreto, setSecreto] = useState<SecretoIntegracion | null>(null);
  const [guia, setGuia] = useState(false);
  const [guiaServicio, setGuiaServicio] = useState<Habilitacion | null>(null);
  const [habil, setHabil] = useState<{ clave: string; filas: Habilitacion[]; error: boolean }>({ clave: "", filas: [], error: false });
  const [ahora] = useState(() => Date.now());

  // Servicios que la compañía puede consultar hoy: habilitaciones activas o por agotarse de esa compañía.
  useEffect(() => {
    if (!compania) return;
    let vigente = true;
    const claveActual = `${compania}|${intento}`;
    (fijaActiva ? habilitaciones.listarPropias() : habilitaciones.listar())
      .then((lista) => {
        const propios = lista.filter((h) => h.tenantId === compania && (ESTADOS_CONSULTABLES as readonly string[]).includes(h.estado));
        return vigente && setHabil({ clave: claveActual, filas: propios, error: false });
      })
      .catch(() => vigente && setHabil({ clave: claveActual, filas: [], error: true }));
    return () => {
      vigente = false;
    };
  }, [compania, intento, fijaActiva]);

  useEffect(() => {
    if (fijaActiva) return; // el admin de IRUC no elige compañía: no pide la lista
    let vigente = true;
    habilitaciones
      .clientes()
      .then((lista) => vigente && setCompanias(lista.map((c) => ({ value: c.id, label: c.nombre }))))
      .catch(() => vigente && avisar("No se pudieron cargar las compañías.", "error"));
    return () => {
      vigente = false;
    };
  }, [avisar, fijaActiva]);

  useEffect(() => {
    if (!compania) return; // sin compañía no se muestra la lista (ver el render)
    let vigente = true;
    const clave = `${compania}|${intento}`;
    listarIntegracionesIruc(compania)
      .then((lista) => vigente && setResultado({ clave, filas: lista, error: false }))
      .catch(() => vigente && setResultado({ clave, filas: [], error: true }));
    return () => {
      vigente = false;
    };
  }, [compania, intento]);

  // Derivado: mientras la respuesta de la compañía y el intento actuales no llega, la vista está cargando.
  const clave = `${compania}|${intento}`;
  const listo = compania !== "" && resultado.clave === clave;
  const status: UiStatus = !compania ? "ready" : !listo ? "loading" : resultado.error ? "error" : "ready";
  const filas = listo && !resultado.error ? resultado.filas : [];

  const claveHabil = `${compania}|${intento}`;
  const habilListo = compania !== "" && habil.clave === claveHabil;
  const filasHabil = habilListo && !habil.error ? habil.filas : [];

  // Filtros por columna (embudo en cada encabezado). Filtran lo que ya cargó la pantalla.
  const columnasFiltroClientes: ColumnaFiltro[] = [
    { id: "cliente", label: "Cliente", tipo: "texto" },
    { id: "identificador", label: "Identificador", tipo: "texto" },
    { id: "estado", label: "Estado", tipo: "seleccion", opciones: (Object.keys(TONO_ESTADO) as EstadoCliente[]).map((e) => ({ value: e, label: TONO_ESTADO[e].texto })) },
    { id: "ultimo", label: "Último uso", tipo: "fecha" },
  ];
  const filtrosClientes = useTablaFiltros({ columnas: columnasFiltroClientes });
  const clientesVisibles = filtrarFilas(filas, filtrosClientes.condiciones, filtrosClientes.busqueda, {
    columnas: {
      cliente: (c: ClienteIntegracion) => c.displayName,
      identificador: (c: ClienteIntegracion) => c.clientId,
      estado: (c: ClienteIntegracion) => estadoDe(c, ahora).tipo,
      ultimo: (c: ClienteIntegracion) => c.lastTokenAt,
    },
    busqueda: (c: ClienteIntegracion) => [c.displayName, c.clientId],
  });

  const columnasFiltroHabil: ColumnaFiltro[] = [
    { id: "servicio", label: "Servicio", tipo: "texto" },
    { id: "campo", label: "Dato que envías", tipo: "texto" },
    { id: "estado", label: "Estado", tipo: "seleccion", opciones: [...new Set(filasHabil.map((h) => h.estado))].map((v) => ({ value: v, label: v })) },
  ];
  const filtrosHabil = useTablaFiltros({ columnas: columnasFiltroHabil });
  const habilVisibles = filtrarFilas(filasHabil, filtrosHabil.condiciones, filtrosHabil.busqueda, {
    columnas: {
      servicio: (h: Habilitacion) => h.servicioNombre,
      campo: (h: Habilitacion) => h.campoConsulta,
      estado: (h: Habilitacion) => h.estado,
    },
    busqueda: (h: Habilitacion) => [h.servicioNombre, h.servicioCodigo],
  });

  const reintentar = useCallback(() => setIntento((n) => n + 1), []);

  const elegirCompania = (valor: string) => {
    setCompania(valor);
    setCreando(false);
  };

  const crear = async () => {
    if (!compania || !nombre.trim() || ocupado === "crear") return;
    setOcupado("crear");
    try {
      const creado = await crearIntegracionIruc(compania, { displayName: nombre, purpose: proposito, prueba });
      setSecreto(creado);
      setNombre("");
      setProposito("");
      setPrueba(false);
      setCreando(false);
      setIntento((n) => n + 1);
      avisar(`Cliente «${creado.client.displayName}» creado. Guarda su secreto: solo se muestra una vez.`);
    } catch (e) {
      avisar(mensajeDeCrear(e), "error");
    } finally {
      setOcupado(null);
    }
  };

  const ejecutarConfirmacion = async () => {
    if (!confirmacion || !compania) return;
    const { accion, cliente } = confirmacion;
    setConfirmacion(null);
    setOcupado(cliente.id);
    try {
      if (accion === "secreto") {
        const nuevo = await rotarSecretoIruc(compania, cliente.id);
        setSecreto(nuevo);
        avisar(`Nuevo secreto generado para «${cliente.displayName}». El anterior ya no funciona.`);
      } else if (accion === "bloquear") {
        await bloquearIntegracionIruc(compania, cliente.id);
        avisar(`«${cliente.displayName}» quedó bloqueado. Ya no puede consultar IRUC.`);
      } else if (accion === "desactivar") {
        await desactivarIntegracionIruc(compania, cliente.id);
        avisar(`«${cliente.displayName}» quedó desactivado. Ya puedes crear otro cliente de API.`);
      } else {
        await desbloquearIntegracionIruc(compania, cliente.id);
        avisar(`«${cliente.displayName}» quedó desbloqueado.`);
      }
      setIntento((n) => n + 1);
    } catch {
      avisar(mensajeDeError(accion, cliente.displayName), "error");
    } finally {
      setOcupado(null);
    }
  };

  const copiar = async (texto: string, etiqueta: string) => {
    try {
      await navigator.clipboard.writeText(texto);
      avisar(`${etiqueta} copiado.`);
    } catch {
      avisar(`No se pudo copiar. Selecciona el ${etiqueta.toLowerCase()} y cópialo a mano.`, "error");
    }
  };

  const columnas: DataTableColumn<ClienteIntegracion>[] = [
    {
      key: "cliente",
      header: encabezadoFiltrable(columnasFiltroClientes, "cliente", filtrosClientes),
      render: (c) => (
        <div className="flex flex-col">
          <span className="font-semibold text-[color:var(--di-text-primary)]">{c.displayName}</span>
          {c.purpose ? <span className="text-xs text-[color:var(--di-text-secondary)]">{c.purpose}</span> : null}
        </div>
      ),
    },
    {
      key: "identificador",
      header: encabezadoFiltrable(columnasFiltroClientes, "identificador", filtrosClientes),
      render: (c) => (
        <div className="flex items-center gap-2">
          <code className="rounded-md bg-[color:var(--di-surface-muted,#f1f5f9)] px-2 py-1 text-xs">{c.clientId}</code>
          <button type="button" onClick={() => void copiar(c.clientId, "Identificador")} className="text-xs font-semibold text-[color:var(--kit-azul-texto)] hover:underline">
            Copiar
          </button>
        </div>
      ),
    },
    {
      key: "estado",
      header: encabezadoFiltrable(columnasFiltroClientes, "estado", filtrosClientes),
      render: (c) => <EtiquetaEstado estado={estadoDe(c, ahora)} />,
    },
    {
      key: "ultimo",
      header: encabezadoFiltrable(columnasFiltroClientes, "ultimo", filtrosClientes),
      render: (c) => <span className="text-sm">{c.lastTokenAt ? fecha(c.lastTokenAt) : "Nunca"}</span>,
    },
    {
      key: "acciones",
      header: "",
      render: (c) => {
        const estado = estadoDe(c, ahora).tipo;
        if (estado === "desactivado") return <span className="text-xs text-[color:var(--di-text-secondary)]">Sin acciones</span>;
        const items = [
          ...(estado !== "bloqueado"
            ? [{ key: "secreto", label: "Generar nuevo secreto", onSelect: () => setConfirmacion({ accion: "secreto", cliente: c }) }]
            : []),
          estado === "activo"
            ? { key: "bloquear", label: "Bloquear cliente", tone: "danger" as const, onSelect: () => setConfirmacion({ accion: "bloquear", cliente: c }) }
            : { key: "desbloquear", label: "Desbloquear cliente", onSelect: () => setConfirmacion({ accion: "desbloquear", cliente: c }) },
          { key: "desactivar", label: "Desactivar cliente", tone: "danger" as const, onSelect: () => setConfirmacion({ accion: "desactivar", cliente: c }) },
        ];
        return <AccionesFila ariaLabel={`Acciones de ${c.displayName}`} items={items} />;
      },
    },
  ];

  const columnasHabil: DataTableColumn<Habilitacion>[] = [
    {
      key: "servicio",
      header: encabezadoFiltrable(columnasFiltroHabil, "servicio", filtrosHabil),
      render: (h) => (
        <div className="flex flex-col">
          <span className="font-semibold text-[color:var(--di-text-primary)]">{h.servicioNombre}</span>
          <code className="text-xs text-[color:var(--di-text-secondary)]">{h.servicioCodigo}</code>
        </div>
      ),
    },
    { key: "campo", header: encabezadoFiltrable(columnasFiltroHabil, "campo", filtrosHabil), render: (h) => h.campoConsulta || "—" },
    {
      key: "estado",
      header: encabezadoFiltrable(columnasFiltroHabil, "estado", filtrosHabil),
      render: (h) => <StatusBadge label={h.estado} tone={h.estado === "Activa" ? "success" : "warning"} />,
    },
    {
      key: "acciones",
      header: "",
      render: (h) => (
        <AccionesFila
          ariaLabel={`Acciones de ${h.servicioNombre}`}
          items={[{ key: "guia", label: "Cómo consultarlo por API", onSelect: () => setGuiaServicio(h) }]}
        />
      ),
    },
  ];

  const pestanas = [
    {
      id: "clientes" as const,
      label: "Clientes de API",
      count: listo && !resultado.error ? filas.length : undefined,
      content: (
        <div className="flex flex-col gap-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm text-[color:var(--di-text-secondary)]">
              Sistemas que consultan con su propio identificador y secreto. Cada uno queda ligado a esta compañía.
            </p>
            <Button onClick={() => setCreando(true)} aria-haspopup="dialog">
              Nuevo cliente de API
            </Button>
          </div>

          <UiStateBoundary status={status} errorMessage="No se pudieron cargar los clientes de API." onRetry={reintentar}>
            {filas.length === 0 ? (
              <EstadoVacio
                titulo="Esta compañía aún no tiene clientes de API"
                mensaje="Crea uno para que sus sistemas consulten IRUC. Las consultas usan el cupo de su habilitación de IRUC."
              />
            ) : (
              <DataTable
                ariaLabel="Clientes de API de IRUC"
                columns={columnas}
                rows={clientesVisibles}
                getRowKey={(c) => c.id}
                emptyContent="Ningún cliente coincide con los filtros elegidos."
              />
            )}
          </UiStateBoundary>
        </div>
      ),
    },
    {
      id: "servicios" as const,
      label: "Servicios que puedes consultar",
      count: habilListo && !habil.error ? filasHabil.length : undefined,
      content: (
        <div className="flex flex-col gap-4">
          <p className="text-sm text-[color:var(--di-text-secondary)]">
            Servicios habilitados para esta compañía. Abre «Cómo consultarlo por API» para ver qué enviar y qué recibe tu sistema.
          </p>
          <UiStateBoundary
            status={habilListo ? (habil.error ? "error" : "ready") : "loading"}
            errorMessage="No se pudieron cargar los servicios habilitados."
            onRetry={reintentar}
          >
            {filasHabil.length === 0 ? (
              <EstadoVacio
                titulo="Esta compañía no tiene servicios habilitados"
                mensaje="Habilita servicios en Habilitaciones para que puedan consultarse por API."
              />
            ) : (
              <DataTable
                ariaLabel="Servicios habilitados para esta compañía"
                columns={columnasHabil}
                rows={habilVisibles}
                getRowKey={(h) => h.id}
                emptyContent="Ningún servicio coincide con los filtros elegidos."
              />
            )}
          </UiStateBoundary>
        </div>
      ),
    },
  ];

  const contenidoClientes = (
    <div className="flex flex-col gap-4">
      <div className="flex flex-col gap-4 rounded-[12px] border border-[color:var(--di-border)] bg-[color:var(--di-surface-elevated)] p-5">
        {superAdmin ? (
          <div className="w-full max-w-md">
            <SearchableSelect label="Compañía" options={companias} value={compania} defaultLabel="Elige una compañía" onChange={elegirCompania} />
          </div>
        ) : (
          <p className="text-sm text-[color:var(--di-text-primary)]">
            Compañía: <strong>{companiaFija?.nombre}</strong>. Crea y gestiona los clientes de API de su compañía.
          </p>
        )}
      </div>
      {compania ? (
        <Pestanas ariaLabel="Secciones de integración" tabs={pestanas} active={pestana} onChange={setPestana} />
      ) : (
        <div className="rounded-[12px] border border-dashed border-[color:var(--di-border)] p-10 text-center text-sm text-[color:var(--di-text-secondary)]">
          Elige una compañía para ver sus servicios y clientes de API.
        </div>
      )}
    </div>
  );

  return (
    <section aria-labelledby="titulo-integracion" className="flex min-w-0 flex-col gap-5 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-integracion"
        aria-labelledby="titulo-integracion"
        titulo="Integración API"
        descripcion="Sistemas externos que consultan IRUC por API, ligados a una compañía con IRUC habilitado"
        icono="integraciones"
        acciones={
          <Button variant="secondary" onClick={() => setGuia(true)}>
            Cómo integrar
          </Button>
        }
      />

      {superAdmin ? (
        <Pestanas
          ariaLabel="Vistas de integración"
          active={vista}
          onChange={setVista}
          tabs={[
            { id: "clientes" as const, label: "Clientes de API", content: contenidoClientes },
            {
              id: "probar" as const,
              label: "Probar por API",
              content: (
                <div className="flex flex-col gap-2">
                  <p className="text-sm text-[color:var(--di-text-secondary)]">
                    Solo Super Admin de FLIT: consulta con tu sesión, en modo prueba. No es un cliente de ninguna compañía.
                  </p>
                  <PruebaApiFlit />
                </div>
              ),
            },
          ]}
        />
      ) : (
        contenidoClientes
      )}

      <Modal
        open={creando}
        title="Nuevo cliente de API"
        description="Al crearlo verás su secreto una sola vez."
        busy={ocupado === "crear"}
        onClose={() => setCreando(false)}
        footer={
          <div className="flex flex-col gap-2">
            {ocupado === "crear" ? <VehicleLoader label="Creando el cliente…" /> : null}
            <div className="flex justify-end gap-2">
              <Button variant="secondary" onClick={() => setCreando(false)} disabled={ocupado === "crear"}>
                Cancelar
              </Button>
              <Button
                type="submit"
                form="nuevo-cliente-api"
                disabled={ocupado !== "crear" && !nombre.trim()}
                aria-disabled={ocupado === "crear" || undefined}
                aria-busy={ocupado === "crear" || undefined}
                className="aria-disabled:cursor-progress aria-disabled:opacity-60"
              >
                Crear cliente
              </Button>
            </div>
          </div>
        }
      >
        <form
          id="nuevo-cliente-api"
          className="grid gap-4"
          onSubmit={(e) => {
            e.preventDefault();
            void crear();
          }}
        >
        <label className="flex flex-col gap-1.5 text-sm font-semibold">
          Nombre del sistema
          <input
            value={nombre}
            onChange={(e) => setNombre(e.target.value)}
            maxLength={120}
            required
            placeholder="Ej.: Portal de concesionario"
            className="rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] px-3 py-2.5 font-normal"
          />
          <span className="text-xs font-normal text-[color:var(--di-text-secondary)]">Así lo verás en la lista.</span>
        </label>
        <label className="flex flex-col gap-1.5 text-sm font-semibold">
          Para qué lo usa (opcional)
          <input
            value={proposito}
            onChange={(e) => setProposito(e.target.value)}
            maxLength={240}
            placeholder="Ej.: Consultar placas desde la venta de vehículos"
            className="rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] px-3 py-2.5 font-normal"
          />
          <span className="text-xs font-normal text-[color:var(--di-text-secondary)]">Una frase que explique el uso.</span>
        </label>
        {superAdmin ? (
          <label className="flex items-start gap-2 text-sm">
            <input type="checkbox" checked={prueba} onChange={(e) => setPrueba(e.target.checked)} className="mt-1" />
            <span>
              <span className="font-semibold">Cliente de prueba de FLIT</span>
              <span className="block text-xs text-[color:var(--di-text-secondary)]">
                Consulta como la consulta de prueba web: sin cupo, sin cobro y sin historial. Solo para la compañía FLIT.
              </span>
            </span>
          </label>
        ) : null}
        </form>
      </Modal>
      {confirmacion ? <DialogoConfirmacion confirmacion={confirmacion} onCancelar={() => setConfirmacion(null)} onConfirmar={() => void ejecutarConfirmacion()} /> : null}
      {guia ? <GuiaIntegracionApi onCerrar={() => setGuia(false)} /> : null}
      {guiaServicio ? (
        <GuiaServicioApi
          codigo={guiaServicio.servicioCodigo}
          nombre={guiaServicio.servicioNombre}
          campoConsulta={guiaServicio.campoConsulta}
          claveConsulta={guiaServicio.claveConsulta}
          camposRespuesta={guiaServicio.camposRespuesta}
          contrato={guiaServicio.contrato}
          onCerrar={() => setGuiaServicio(null)}
        />
      ) : null}
      {secreto ? <DialogoSecreto secreto={secreto} onCopiar={() => void copiar(secreto.clientSecret, "Secreto")} onCerrar={() => setSecreto(null)} /> : null}
    </section>
  );
}


const TONO_ESTADO: Record<EstadoCliente, { texto: string; tono: StatusTone }> = {
  activo: { texto: "Activo", tono: "success" },
  bloqueado: { texto: "Bloqueado", tono: "danger" },
  temporal: { texto: "Bloqueo temporal", tono: "warning" },
  desactivado: { texto: "Desactivado", tono: "neutral" },
};

/** Etiqueta de estado del sistema (`StatusBadge`), igual que en Trámites. */
function EtiquetaEstado({ estado }: { estado: { tipo: EstadoCliente; detalle?: string } }) {
  const { texto, tono } = TONO_ESTADO[estado.tipo];
  return (
    <span className="flex flex-col gap-1">
      <StatusBadge label={texto} tone={tono} />
      {estado.detalle ? <span className="text-xs text-[color:var(--di-text-secondary)]">{estado.detalle}</span> : null}
    </span>
  );
}

function DialogoConfirmacion({ confirmacion, onCancelar, onConfirmar }: { confirmacion: NonNullable<Confirmacion>; onCancelar: () => void; onConfirmar: () => void }) {
  const { accion, cliente } = confirmacion;
  const textos = {
    secreto: {
      titulo: "Generar un secreto nuevo",
      cuerpo: `El secreto actual de «${cliente.displayName}» dejará de funcionar. Actualiza el sistema que lo usa con el secreto nuevo.`,
      boton: "Generar secreto",
      peligro: false,
    },
    bloquear: {
      titulo: "Bloquear cliente",
      cuerpo: `«${cliente.displayName}» no podrá obtener tokens de acceso ni consultar IRUC hasta que lo desbloquees.`,
      boton: "Bloquear",
      peligro: true,
    },
    desbloquear: {
      titulo: "Desbloquear cliente",
      cuerpo: `«${cliente.displayName}» volverá a poder consultar IRUC con su secreto actual.`,
      boton: "Desbloquear",
      peligro: false,
    },
    desactivar: {
      titulo: "Desactivar cliente",
      cuerpo: `«${cliente.displayName}» dejará de consultar IRUC y no se puede volver a activar. Para seguir integrando, crea otro cliente de API. Esta acción no se puede deshacer.`,
      boton: "Desactivar",
      peligro: true,
    },
  }[accion];
  return (
    <Modal
      open
      title={textos.titulo}
      size="sm"
      onClose={onCancelar}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onCancelar}>
            Cancelar
          </Button>
          <Button variant={textos.peligro ? "alerta" : "primary"} onClick={onConfirmar}>
            {textos.boton}
          </Button>
        </div>
      }
    >
      <p className="text-sm text-[color:var(--di-text-secondary)]">{textos.cuerpo}</p>
    </Modal>
  );
}

function DialogoSecreto({ secreto, onCopiar, onCerrar }: { secreto: SecretoIntegracion; onCopiar: () => void; onCerrar: () => void }) {
  return (
    <Modal
      open
      title={`Secreto de «${secreto.client.displayName}»`}
      onClose={onCerrar}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onCopiar}>
            Copiar secreto
          </Button>
          <Button onClick={onCerrar}>Listo, ya lo guardé</Button>
        </div>
      }
    >
      <p className="text-sm font-semibold text-[color:var(--kit-rojo)]">Guárdalo ahora. Por seguridad no volvemos a mostrarlo.</p>
      <div className="mt-3 break-all rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface)] p-3 font-mono text-sm">
        {secreto.clientSecret}
      </div>
    </Modal>
  );
}

/**
 * Motivo real cuando el servidor rechaza el alta (p. ej. ya hay un cliente activo en la compañía). Solo se usa el texto del
 * servidor en errores de negocio (4xx); los fallos técnicos muestran un mensaje genérico.
 */
function mensajeDeCrear(e: unknown): string {
  if (e instanceof ApiError && e.status >= 400 && e.status < 500 && e.message && !e.message.startsWith("Error ")) {
    return e.message;
  }
  return "No se pudo crear el cliente. Revisa el nombre e intenta de nuevo.";
}

/** Mensaje claro para cada acción que falla. */
function mensajeDeError(accion: "secreto" | "bloquear" | "desbloquear" | "desactivar", nombre: string): string {
  if (accion === "secreto") return `No se pudo generar el secreto de «${nombre}». Desbloquéalo si está bloqueado e intenta de nuevo.`;
  if (accion === "bloquear") return `No se pudo bloquear «${nombre}». Intenta de nuevo.`;
  if (accion === "desactivar") return `No se pudo desactivar «${nombre}». Intenta de nuevo.`;
  return `No se pudo desbloquear «${nombre}». Intenta de nuevo.`;
}

/**
 * Estado que ve el usuario. El bloqueo que pone «Bloquear» va en `lockedUntil` (fecha indefinida); un bloqueo temporal
 * por intentos fallidos también usa `lockedUntil`, pero con una fecha cercana que se libera sola.
 */
function estadoDe(c: ClienteIntegracion, ahora: number): { tipo: EstadoCliente; detalle?: string } {
  if (!c.isActive) return { tipo: "desactivado" };
  const hasta = c.lockedUntil ? Date.parse(c.lockedUntil) : 0;
  if (hasta >= DESDE_BLOQUEO_INDEFINIDO) return { tipo: "bloqueado" };
  if (hasta > ahora) return { tipo: "temporal", detalle: `Se libera solo el ${fecha(c.lockedUntil as string)}` };
  return { tipo: "activo" };
}

function fecha(iso: string): string {
  return new Date(iso).toLocaleString("es-CO", { timeZone: "America/Bogota", dateStyle: "short", timeStyle: "short" });
}
