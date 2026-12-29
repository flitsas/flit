"use client";

import { MandatarioValidacionEtiqueta } from "./MandatarioValidacionEtiqueta";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { Pagination } from "@/components/atom/Pagination";
import { RowActions } from "@/components/atom/RowActions";
import { EncabezadoFiltrable } from "@/components/atom/FiltroColumna";
import { SearchInput } from "@/components/atom/SearchInput";
import { FilaVaciaFiltros } from "@/components/atom/FilaVaciaFiltros";
import { usePaginacion } from "@/components/atom/usePaginacion";
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from "@/components/atom/table-styles";
import {
  createCompanyMandateSigner,
  deleteCompanyMandateSigner,
  fetchCompanyMandateSignerImpact,
  fetchCompanyMandateSigners,
  fetchCompanyTransitOffices,
  inactivateCompanyMandateSigner,
  reactivateCompanyMandateSigner,
  reconcileCompanyMandateSignerIdentity,
  resendCompanyMandateSignerIdentity,
  updateCompanyMandateSigner,
  type CompanyMandateSignerInput,
  type CompanyTransitOfficeOption,
  type MandateSigner,
  type OrganismMandateSigner,
} from "@/lib/api/admin-mandate-signers";
import {
  fetchAsignacionFlitDeCompania,
  type FlitAsignacionCompania,
} from "@/lib/api/flit-mandatario-lectura";
import { describirFirmaFlit } from "@/lib/plataforma/mandatario-flit-lectura";
import { useConsultaLectura } from "@/lib/plataforma/useConsultaLectura";
import { avisoPrevaleceOrganismo, explicarFirmaOrganismo } from "@/lib/plataforma/mandatario-organismo";
import { getToken } from "@/lib/api/client";
import { decodeJwtPayload } from "@/lib/auth/jwt";
import { formatDocumentWithType } from "@/lib/display/document-number";
import { motivoSinFirma, organismosSinMedioDeFirma } from "@/lib/plataforma/mandatario-firma";
import { etiquetaModelo, modeloDe, presentarVigencia } from "@/lib/plataforma/mandatario-vigencia";
import { MODELOS_MANDATARIO } from "@/lib/plataforma/mandatario-modelo";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import {
  puedeCrearMandatarios,
  puedeEditarMandatario,
  puedeEliminarMandatario,
  tieneCandadoDelOrganismo,
} from "@/lib/plataforma/mandatario-permisos";
import {
  mensajeErrorAccion,
  mensajeResultadoBaja,
  mensajeResultadoReactivar,
  type AccionBaja,
} from "@/lib/plataforma/mandatario-baja";
import {
  mensajeErrorReenvio,
  mensajeReenvio,
  mensajeValidacionTrasGuardar,
  presentarValidacion,
  puedeReenviarValidacion,
  requiereValidacionPropia,
  sincronizarValidacionesEnCurso,
} from "@/lib/plataforma/mandatario-validacion";
import { useSincronizarValidacionesEnCurso } from "@/lib/plataforma/useSincronizarValidacionesEnCurso";
import {
  rlOutlinedActionClass,
  rlOutlinedActionStyle,
  rlPrimaryCtaClass,
  rlPrimaryCtaStyle,
} from "../legal-representatives/rl-flit-styles";
import { CompanyMandatarioForm } from "./CompanyMandatarioForm";
import { FormatosContratoModal } from "./FormatosContratoModal";
import { MandatarioBajaDialog } from "./MandatarioBajaDialog";
import { MandatarioCandado } from "./MandatarioCandado";
import { MandatarioOrganismos } from "./MandatarioOrganismos";
import { MandatarioVigenciaBadge } from "./MandatarioVigenciaBadge";

/** Fila de la lista: mandatario propio de la compañía o creado por el organismo (solo lectura). */
type Fila =
  | { tipo: "propio"; signer: MandateSigner }
  | { tipo: "organismo"; signer: OrganismMandateSigner }
  | { tipo: "flit"; signer: FlitAsignacionCompania };

/** Vigencia tal como la pinta `MandatarioVigenciaBadge` (sin vigencia y desconocido se ven igual: «—»). */
const claveVigencia = (s: MandateSigner) => {
  const e = presentarVigencia(s).estado;
  return e === "desconocido" ? "sin_vigencia" : e;
};
/** Validación tal como la pinta la celda: solo aplica con validación de identidad propia. */
const claveValidacion = (s: MandateSigner) =>
  requiereValidacionPropia(s) ? presentarValidacion(s.identityStatus).estado : "no_aplica";

const OPCIONES_VIGENCIA = [
  { value: "vigente", label: "Vigente" },
  { value: "por_vencer", label: "Por vencer" },
  { value: "vencido", label: "Vencido" },
  { value: "inactivo", label: "Inactivo" },
  { value: "no_vigente", label: "Aún no vigente" },
  { value: "sin_vigencia", label: "Sin vigencia" },
];
const OPCIONES_VALIDACION = [
  { value: "valid", label: presentarValidacion("valid").texto },
  { value: "pending", label: presentarValidacion("pending").texto },
  { value: "identity_expired", label: presentarValidacion("identity_expired").texto },
  { value: "expired", label: presentarValidacion("expired").texto },
  { value: "none", label: presentarValidacion("none").texto },
  { value: "no_aplica", label: "No aplica" },
];

/**
 * HU #11202 — mandatarios gestionados desde el configurador de la COMPAÑÍA.
 *
 * Antes los registraba cada organismo de tránsito y elegía a qué compañías aplicaban. Se invierte: la
 * empresa da de alta a su mandatario una sola vez y marca en cuáles de sus organismos aplica, que es
 * como funciona en la práctica —el mandatario es de la empresa, no del organismo—.
 */
export function CompanyMandatariosPanel({
  tenantId,
  networkHeadId,
}: {
  tenantId: string;
  networkHeadId?: string | null;
}) {
  const { show } = useToast();
  const [status, setStatus] = useState<UiStatus>("loading");
  // Bug #13055 — paginación en cliente con filas por página, como el listado de trámites.
  const pg = usePaginacion("mandate-signers.CompanyMandatariosPanel");
  const [signers, setSigners] = useState<MandateSigner[]>([]);
  // HU #15270 — los que creó el organismo para esta compañía.
  const [delOrganismo, setDelOrganismo] = useState<OrganismMandateSigner[]>([]);
  const [offices, setOffices] = useState<CompanyTransitOfficeOption[]>([]);
  const [formOpen, setFormOpen] = useState(false);
  const [formatosOpen, setFormatosOpen] = useState(false);
  const [editing, setEditing] = useState<MandateSigner | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  // HU #13140 — diálogo de confirmación previa para desactivar o eliminar.
  const [baja, setBaja] = useState<{ signer: MandateSigner; accion: AccionBaja } | null>(null);
  // HU #13139 — el Gestor/Radicador no ve crear, editar ni eliminar.
  const [canCreate] = useState(() => puedeCrearMandatarios(decodeJwtPayload(getToken())));

  // HU #15266 — asignación del Mandatario de FLIT. La cabeza de red no la consulta: la API solo la
  // entrega a la propia compañía y al Super Admin.
  const consultaFlit = useCallback(
    async (signal: AbortSignal) =>
      networkHeadId ? null : fetchAsignacionFlitDeCompania(tenantId, signal),
    [tenantId, networkHeadId],
  );
  const flit = useConsultaLectura(consultaFlit);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        let organismList: OrganismMandateSigner[] = [];
        const [signerList, officeList] = await Promise.all([
          fetchCompanyMandateSigners(tenantId, signal, networkHeadId, (l) => {
            organismList = l;
          }),
          fetchCompanyTransitOffices(tenantId, signal, networkHeadId),
        ]);
        if (signal?.aborted) {
          return;
        }
        setSigners(signerList);
        setOffices(officeList);
        setDelOrganismo(organismList);
        setStatus(signerList.length + organismList.length === 0 ? "empty" : "ready");
        // Como la pantalla de espera del trámite: si alguna validación en curso ya se resolvió y el aviso
        // del proveedor no llegó, la consulta la actualiza y se recarga la lista.
        const cambio = await sincronizarValidacionesEnCurso(signerList, (s) =>
          reconcileCompanyMandateSignerIdentity(tenantId, s.id, networkHeadId),
        );
        if (cambio && !signal?.aborted) {
          setSigners(await fetchCompanyMandateSigners(tenantId, signal, networkHeadId));
        }
      } catch {
        if (!signal?.aborted) {
          setStatus("error");
        }
      }
    },
    [tenantId, networkHeadId],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API con AbortController
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  // Mientras la lista está abierta, las validaciones en curso se siguen consultando solas.
  useSincronizarValidacionesEnCurso(
    signers,
    (s) => reconcileCompanyMandateSignerIdentity(tenantId, s.id, networkHeadId),
    // Solo la lista, sin el cargador: el cambio llega mientras el gestor está mirando.
    () =>
      void fetchCompanyMandateSigners(tenantId, undefined, networkHeadId).then(
        setSigners,
        () => undefined,
      ),
  );

  const officeNameById = useMemo(
    () => new Map(offices.map((o) => [o.transitOfficeId, o.name])),
    [offices],
  );

  const handleSubmit = async (input: CompanyMandateSignerInput) => {
    const saved = editing
      ? await updateCompanyMandateSigner(tenantId, editing.id, input, networkHeadId)
      : await createCompanyMandateSigner(tenantId, input, networkHeadId);
    setFormOpen(false);
    setEditing(null);
    const base = editing ? "Mandatario actualizado." : "Mandatario registrado.";
    const validacion = mensajeValidacionTrasGuardar(saved, input.email);
    show(
      validacion ? `${base} ${validacion}` : base,
      saved.identity === "failed" ? "error" : "success",
    );
    await load();
    return saved;
  };

  // HU #13140 — la baja (desactivar o eliminar) la confirma el diálogo, que ya consultó el impacto.
  const ejecutarBaja = async (
    signer: MandateSigner,
    accion: AccionBaja,
    confirmarImpacto: boolean,
  ) => {
    const outcome =
      accion === "eliminar"
        ? await deleteCompanyMandateSigner(tenantId, signer.id, confirmarImpacto, networkHeadId)
        : await inactivateCompanyMandateSigner(tenantId, signer.id, networkHeadId);
    show(mensajeResultadoBaja(signer.fullName, accion, outcome), "success");
    await load();
  };

  const handleReactivar = async (signer: MandateSigner) => {
    setBusyId(signer.id);
    try {
      const result = await reactivateCompanyMandateSigner(tenantId, signer.id, networkHeadId);
      show(mensajeResultadoReactivar(signer.fullName, result), "success");
      await load();
    } catch (err) {
      show(mensajeErrorAccion(err), "error");
    } finally {
      setBusyId(null);
    }
  };

  // HU #13248 — «Reenviar validación»: la ficha y la fila usan la misma llamada.
  const reenviarValidacion = (signer: MandateSigner) =>
    resendCompanyMandateSignerIdentity(tenantId, signer.id, networkHeadId);

  const handleReenviarFila = async (signer: MandateSigner) => {
    setBusyId(signer.id);
    try {
      const result = await reenviarValidacion(signer);
      show(mensajeReenvio(result, signer.email), "success");
      await load();
    } catch (err) {
      show(mensajeErrorReenvio(err), "error");
    } finally {
      setBusyId(null);
    }
  };

  const openCreate = () => {
    setEditing(null);
    setFormOpen(true);
  };

  /**
   * HU #11717 — organismos donde el mandatario está habilitado pero no podría firmar. Se calcula con
   * la misma regla que impone el backend al parametrizar, para que la consola no diga una cosa y el
   * guardado otra. Solo aplica a la Persona natural: la jurídica y el formato en blanco no firman.
   */
  const sinFirmaPorSigner = (signer: MandateSigner) =>
    modeloDe(signer) === "natural" && signer.isActive
      ? organismosSinMedioDeFirma(signer.transitOfficeIds ?? [], signer)
      : [];

  // HU #14002 — filtros por columna (estándar #13997) en cliente; la paginación va DESPUÉS.
  // Cada valor sale de la MISMA función que pinta la celda, para que el filtro coincida con lo que se ve.
  const columnasFiltro = useMemo<ColumnaFiltro[]>(
    () => [
      { id: "mandatario", label: "Mandatario", tipo: "texto" },
      { id: "documento", label: "Documento", tipo: "texto" },
      {
        id: "modelo",
        label: "Modelo",
        tipo: "seleccion",
        opciones: MODELOS_MANDATARIO.map((m) => ({ value: m.value, label: m.label })),
      },
      { id: "vigencia", label: "Vigencia", tipo: "seleccion", opciones: OPCIONES_VIGENCIA },
      { id: "validacion", label: "Validación", tipo: "seleccion", opciones: OPCIONES_VALIDACION },
      {
        id: "organismos",
        label: "Organismos",
        tipo: "seleccion",
        opciones: offices.map((o) => ({ value: o.transitOfficeId, label: o.name })),
      },
    ],
    [offices],
  );
  const { setPage } = pg;
  const volverAPrimeraPagina = useCallback(() => setPage(1), [setPage]);
  const filtros = useTablaFiltros({ columnas: columnasFiltro, onCambio: volverAPrimeraPagina });
  // Buscador de arriba (tal cual estaba antes de la épica): nombre o documento, sin puntos ni espacios.
  const [search, setSearch] = useState("");
  const normaliza = (v: string) => v.toLowerCase().replace(/[\s.\-]/g, "");
  // HU #15270 — los del organismo van primero (prevalecen) y comparten buscador, embudos y paginación.
  const filas = useMemo<Fila[]>(
    () => [
      // HU #15266 — va primero: prevalece sobre los demás.
      ...(flit.datos ? [{ tipo: "flit" as const, signer: flit.datos }] : []),
      ...delOrganismo.map((signer) => ({ tipo: "organismo" as const, signer })),
      ...signers.map((signer) => ({ tipo: "propio" as const, signer })),
    ],
    [flit.datos, delOrganismo, signers],
  );
  const filtrados = useMemo(() => {
    const q = normaliza(search.trim());
    const propio = (f: Fila) => (f.tipo === "propio" ? f.signer : null);
    // Embudos del encabezado (AND entre columnas); el buscador de arriba se combina con ellos.
    const porColumna = filtrarFilas(filas, filtros.condicionesTotales, "", {
      columnas: {
        mandatario: (f) => f.signer.fullName,
        documento: (f) => propio(f)?.documentNumber ?? "",
        modelo: (f) => (f.tipo === "propio" ? modeloDe(f.signer) : ""),
        vigencia: (f) => (f.tipo === "propio" ? claveVigencia(f.signer) : ""),
        validacion: (f) =>
          f.tipo === "propio"
            ? claveValidacion(f.signer)
            : f.tipo === "flit"
              ? presentarValidacion(f.signer.identityStatus).estado
              : "",
        organismos: (f) =>
          f.tipo === "propio"
            ? (f.signer.transitOfficeIds ?? [])
            : f.tipo === "flit"
              ? f.signer.offices.map((o) => o.transitOfficeId)
              : [f.signer.transitOfficeId],
      },
    });
    if (!q) return porColumna;
    return porColumna.filter(
      (f) =>
        normaliza(f.signer.fullName).includes(q) ||
        normaliza(propio(f)?.documentNumber ?? "").includes(q),
    );
  }, [filas, filtros.condicionesTotales, search]);
  // AC3 — el aviso cuenta sobre TODOS los mandatarios, no sobre los filtrados.
  const sinValidar = signers.filter(
    // HU #14789 — la identidad vencida por rango sigue aprobada: no cuenta como «sin validación aprobada».
    (x) =>
      x.isActive &&
      requiereValidacionPropia(x) &&
      x.identityStatus !== "valid" &&
      x.identityStatus !== "identity_expired",
  ).length;

  const sinOrganismos = offices.length === 0;
  const conFormato = offices.some((o) => o.formatName);
  // HU #15270 — organismos con mandatario propio del organismo: ahí no se configura otro.
  const ocupados = new Map(delOrganismo.map((o) => [o.transitOfficeId, o.transitOfficeName]));
  // Épica #15144: si un organismo ya creó el mandatario, el alta queda deshabilitada.
  const altaBloqueada = ocupados.size > 0;
  const firmaFlitEn = new Set(
    flit.datos?.identityApproved
      ? flit.datos.offices.filter((o) => o.signer.isFlit).map((o) => o.transitOfficeId)
      : [],
  );
  const firmaOtroEn = new Set(delOrganismo.filter((o) => o.signing).map((o) => o.transitOfficeId));
  // Con asignación de FLIT la lista no está vacía aunque la compañía no tenga mandatarios.
  const estadoLista: UiStatus = status === "empty" && flit.datos ? "ready" : status;
  // La consulta de FLIT es informativa: no frena el alta ni tapa la lista propia mientras llega.
  const cargada = status === "ready" || status === "empty";
  // Al editar se conservan los organismos que el mandatario ya tenía; solo se bloquea agregar.
  const elegibles = offices.filter(
    (o) => !ocupados.has(o.transitOfficeId) || editing?.transitOfficeIds?.includes(o.transitOfficeId),
  );
  const noElegibles = offices
    .filter((o) => !elegibles.includes(o))
    .map((o) => ocupados.get(o.transitOfficeId) ?? o.name);

  return (
    <div className="space-y-4">
      {cargada && sinOrganismos && (
        <p
          className="rounded-xl border px-3 py-2 text-xs"
          style={{ borderColor: "var(--badge-warning-border)", background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)" }}
          role="status"
        >
          Esta compañía todavía no tiene organismos de tránsito habilitados. Habilítalos en la
          matriz de organismos antes de registrar mandatarios: sin organismo no hay dónde
          aplicarlos.
        </p>
      )}

      {(conFormato || canCreate) && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          {conFormato ? (
            <button
              type="button"
              className={rlOutlinedActionClass}
              style={rlOutlinedActionStyle}
              onClick={() => setFormatosOpen(true)}
            >
              <Icono nombre="documento" className="h-4 w-4" />
              Formatos de contrato
            </button>
          ) : (
            <span />
          )}
          {canCreate && (
            <button
              type="button"
              className={rlPrimaryCtaClass}
              style={rlPrimaryCtaStyle}
              onClick={openCreate}
              disabled={!cargada || sinOrganismos || altaBloqueada}
              aria-describedby={cargada && altaBloqueada ? "mandatario-alta-bloqueada" : undefined}
            >
              Nuevo mandatario
            </button>
          )}
        </div>
      )}

      {canCreate && cargada && altaBloqueada && (
        <p id="mandatario-alta-bloqueada" className="text-right text-xs text-muted-foreground">
          No puedes crear otro mandatario: {[...ocupados.values()].join(", ")} ya tiene uno creado por el organismo.
        </p>
      )}

      {formatosOpen && (
        <FormatosContratoModal offices={offices} onClose={() => setFormatosOpen(false)} />
      )}

      {/* Bug #13055 — tabla homologada con la de Trámites: loader del carrito, cabecera y filas de
          table-styles y acciones con RowActions (antes: gris genérico y botones de texto). */}
      {flit.error && status !== "loading" ? (
        <UiStateBoundary
          status="error"
          errorMessage="No se pudo consultar el Mandatario de FLIT."
          onRetry={flit.reintentar}
        />
      ) : null}

      {status === "loading" || (status === "empty" && flit.cargando) ? (
        <CarLoaderModal label="Cargando mandatarios…" />
      ) : (
        <UiStateBoundary
          status={estadoLista}
          emptyMessage="Esta compañía no tiene mandatarios registrados."
          errorMessage="No se pudieron cargar los mandatarios."
          onRetry={() => void load()}
          skeletonRows={4}
        >
          <div className="flex flex-wrap items-center gap-3">
            <SearchInput
              value={search}
              onChange={(v) => {
                setSearch(v);
                pg.setPage(1);
              }}
              label="Buscar mandatarios"
              placeholder="Buscar por nombre o documento…"
              className="max-w-md flex-1"
            />
            <p
              className="text-xs text-muted-foreground"
              data-testid="mandatarios-resumen"
            >
              {filas.length} {filas.length === 1 ? "mandatario" : "mandatarios"}
              {sinValidar > 0 ? ` · ${sinValidar} sin validación aprobada` : ""}
            </p>
          </div>

          {ocupados.size > 0 && (
            <ul
              className="space-y-1 rounded-xl border px-3 py-2 text-xs"
              style={{ borderColor: "var(--badge-warning-border)", background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)" }}
              aria-label="Avisos de mandatarios del organismo"
            >
              {[...ocupados].map(([id, nombre]) => (
                <li key={id}>{avisoPrevaleceOrganismo(nombre, firmaFlitEn.has(id), firmaOtroEn.has(id))}</li>
              ))}
            </ul>
          )}

          {
            <div className={TABLA_TARJETA_CLS}>
              <div className="overflow-x-auto">
                <table
                  className={`text-xs ${TABLA_MOVIL_TABLE_CLS}`}
                  style={{ width: "100%", borderCollapse: "separate", borderSpacing: "0 8px" }}
                >
                  <caption className="sr-only">Mandatarios de la compañía</caption>
                  <thead className={TABLA_MOVIL_THEAD_CLS}>
                    <tr>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS} rounded-l-xl`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="mandatario">
                          Mandatario
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="documento">
                          Documento
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="modelo">
                          Modelo
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="vigencia">
                          Vigencia
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="validacion">
                          Validación
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS}`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        <EncabezadoFiltrable filtros={filtros} columnaId="organismos">
                          Organismos
                        </EncabezadoFiltrable>
                      </th>
                      <th
                        scope="col"
                        className={`${TABLA_HEADER_CELL_CLS} rounded-r-xl text-right`}
                        style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                      >
                        Acciones
                      </th>
                    </tr>
                  </thead>
                  <tbody className={TABLA_MOVIL_TBODY_CLS}>
                    {filtrados.length === 0 ? (
                      <FilaVaciaFiltros
                        columnas={7}
                        mensaje="Ningún mandatario coincide con los filtros"
                        onLimpiar={() => {
                          filtros.limpiar();
                          setSearch("");
                        }}
                      />
                    ) : null}
                    {pg.paginar(filtrados).map((fila) => {
                      if (fila.tipo === "flit") {
                        return <FilaDeFlit key="flit" signer={fila.signer} />;
                      }
                      if (fila.tipo === "organismo") {
                        return (
                          <FilaDelOrganismo
                            key={`organismo-${fila.signer.id}-${fila.signer.transitOfficeId}`}
                            signer={fila.signer}
                          />
                        );
                      }
                      const signer = fila.signer;
                      // HU #13139 — candado: lo configuró el organismo y este actor no lo puede tocar.
                      const candado = tieneCandadoDelOrganismo(signer);
                      const puedeEditar = canCreate && puedeEditarMandatario(signer);
                      return (
                        <tr
                          key={signer.id}
                          className={`${candado ? "bg-secondary" : "bg-card"} ${TABLA_ROW_HOVER_CLS} ${TABLA_MOVIL_ROW_CLS}`}
                          data-candado={candado ? "true" : undefined}
                        >
                          <td
                            data-label="Mandatario"
                            className={`rounded-l-xl border-y border-l px-4 py-3 ${signer.isActive ? "" : "opacity-60"} ${TABLA_MOVIL_CELL_CLS} ${TABLA_MOVIL_CELL_TITULO_CLS}`}
                            style={{ borderColor: "var(--border)" }}
                          >
                            <span className="font-semibold">{signer.fullName}</span>
                            {candado && <MandatarioCandado />}
                          </td>
                          <td
                            data-label="Documento"
                            className={`border-y px-4 py-3 font-mono ${signer.isActive ? "" : "opacity-60"} ${TABLA_MOVIL_CELL_CLS}`}
                            style={{ borderColor: "var(--border)" }}
                          >
                            {formatDocumentWithType(signer.documentType, signer.documentNumber)}
                          </td>
                          <td
                            data-label="Modelo"
                            className={`border-y px-4 py-3 ${signer.isActive ? "" : "opacity-60"} ${TABLA_MOVIL_CELL_CLS}`}
                            style={{ borderColor: "var(--border)" }}
                          >
                            {etiquetaModelo(signer)}
                          </td>
                          <td data-label="Vigencia" className={`border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`} style={{ borderColor: "var(--border)" }}>
                            <MandatarioVigenciaBadge signer={signer} />
                          </td>
                          <td
                            data-label="Validación"
                            className={`border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`}
                            style={{ borderColor: "var(--border)" }}
                            data-testid="mandatario-validacion-celda"
                          >
                            {requiereValidacionPropia(signer) ? (
                              <MandatarioValidacionEtiqueta signer={signer} />
                            ) : (
                              <span aria-label="No aplica">—</span>
                            )}
                          </td>
                          <td
                            data-label="Organismos"
                            className={`border-y px-4 py-3 ${signer.isActive ? "" : "opacity-60"} ${TABLA_MOVIL_CELL_CLS}`}
                            style={{ borderColor: "var(--border)" }}
                          >
                            <MandatarioOrganismos
                              signerName={signer.fullName}
                              ids={signer.transitOfficeIds ?? []}
                              nombrePorId={officeNameById}
                              sinFirmaIds={sinFirmaPorSigner(signer)}
                              motivo={motivoSinFirma(signer)}
                            />
                          </td>
                          <td
                            data-label="Acciones"
                            className={`rounded-r-xl border-y border-r px-4 py-3 text-right ${TABLA_MOVIL_CELL_CLS}`}
                            style={{ borderColor: "var(--border)" }}
                          >
                            <RowActions
                              actions={
                                !puedeEditar
                                  ? []
                                  : [
                                      {
                                        icon: iconoComo("lapiz"),
                                        label: `Editar mandatario ${signer.fullName}`,
                                        onClick: () => {
                                          setEditing(signer);
                                          setFormOpen(true);
                                        },
                                        tone: "primary",
                                      },
                                      ...(puedeReenviarValidacion(signer)
                                        ? [
                                            {
                                              icon: iconoComo("radicacion"),
                                              label: `Reenviar validación a ${signer.fullName}`,
                                              onClick: () => void handleReenviarFila(signer),
                                              disabled: busyId === signer.id,
                                            },
                                          ]
                                        : []),
                                      signer.isActive
                                        ? {
                                            icon: iconoComo("persona"),
                                            label: `Desactivar mandatario ${signer.fullName}`,
                                            onClick: () =>
                                              setBaja({ signer, accion: "desactivar" }),
                                            tone: "danger",
                                            disabled: busyId === signer.id,
                                          }
                                        : {
                                            icon: iconoComo("reintento"),
                                            label: `Reactivar mandatario ${signer.fullName}`,
                                            onClick: () => void handleReactivar(signer),
                                            disabled: busyId === signer.id,
                                          },
                                      ...(puedeEliminarMandatario(signer)
                                        ? [
                                            {
                                              icon: iconoComo("papelera"),
                                              label: `Eliminar mandatario ${signer.fullName}`,
                                              onClick: () =>
                                                setBaja({ signer, accion: "eliminar" }),
                                              tone: "danger" as const,
                                              disabled: busyId === signer.id,
                                            },
                                          ]
                                        : []),
                                    ]
                              }
                            />
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>

              {filtrados.length > 0 ? (
                <Pagination
                  page={pg.page}
                  pageSize={pg.pageSize}
                  totalCount={filtrados.length}
                  onPageChange={pg.setPage}
                  onPageSizeChange={pg.setPageSize}
                  noun="mandatarios"
                />
              ) : null}
            </div>
          }
        </UiStateBoundary>
      )}

      {baja && (
        <MandatarioBajaDialog
          signer={baja.signer}
          accion={baja.accion}
          loadImpact={(signal) =>
            fetchCompanyMandateSignerImpact(tenantId, baja.signer.id, signal, networkHeadId)
          }
          onConfirm={(confirmar) => ejecutarBaja(baja.signer, baja.accion, confirmar)}
          onClose={() => setBaja(null)}
          officeLabel={(id) => officeNameById.get(id) ?? "un organismo"}
          companyLabel={(id) => (id === tenantId ? "Esta compañía" : "Otra compañía de la red")}
        />
      )}

      {formOpen && (
        <CompanyMandatarioForm
          tenantId={tenantId}
          networkHeadId={networkHeadId}
          offices={elegibles}
          organismosOcupados={noElegibles}
          ownerCompanyIds={[tenantId]}
          editing={editing}
          onCancel={() => {
            setFormOpen(false);
            setEditing(null);
          }}
          onSubmit={handleSubmit}
          onResend={reenviarValidacion}
        />
      )}
    </div>
  );
}

/** HU #15270 — mandatario creado por el organismo: se consulta, no se edita ni se elimina. */
function FilaDelOrganismo({ signer }: { signer: OrganismMandateSigner }) {
  const celda = `border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`;
  const borde = { borderColor: "var(--border)" };
  return (
    <tr className={`bg-secondary ${TABLA_MOVIL_ROW_CLS}`} data-origen="organismo">
      <td
        data-label="Mandatario"
        className={`rounded-l-xl border-l ${celda} ${TABLA_MOVIL_CELL_TITULO_CLS}`}
        style={borde}
      >
        <span className="font-semibold">{signer.fullName}</span>
        <span className="mt-0.5 flex items-center gap-1 text-xs font-normal text-muted-foreground">
          <Icono nombre="candado" className="h-3 w-3" />
          Creado por el organismo
        </span>
      </td>
      {["Documento", "Modelo", "Vigencia", "Validación"].map((columna) => (
        <td key={columna} data-label={columna} className={celda} style={borde}>
          <span aria-label="No disponible">—</span>
        </td>
      ))}
      <td data-label="Organismos" className={celda} style={borde}>
        {signer.transitOfficeName}
        {signer.signing ? (
          <span className="mt-0.5 block text-xs text-muted-foreground">{explicarFirmaOrganismo(signer.signing)}</span>
        ) : null}
      </td>
      <td data-label="Acciones" className={`rounded-r-xl border-r text-right ${celda}`} style={borde}>
        <span className="text-muted-foreground">Solo lectura</span>
      </td>
    </tr>
  );
}

/** HU #15266 — Mandatario de FLIT asignado a la compañía: solo lectura y sin otras compañías. */
function FilaDeFlit({ signer }: { signer: FlitAsignacionCompania }) {
  const celda = `border-y px-4 py-3 ${TABLA_MOVIL_CELL_CLS}`;
  const borde = { borderColor: "var(--border)" };
  return (
    <tr className={`bg-secondary ${TABLA_MOVIL_ROW_CLS}`} data-origen="flit">
      <td
        data-label="Mandatario"
        className={`rounded-l-xl border-l ${celda} ${TABLA_MOVIL_CELL_TITULO_CLS}`}
        style={borde}
      >
        <span className="font-semibold">{signer.fullName}</span>
        <span className="mt-0.5 flex items-center gap-1 text-xs font-normal text-muted-foreground">
          <Icono nombre="candado" className="h-3 w-3" />
          Mandatario de FLIT
        </span>
      </td>
      {["Documento", "Modelo", "Vigencia"].map((columna) => (
        <td key={columna} data-label={columna} className={celda} style={borde}>
          <span aria-label="No disponible">—</span>
        </td>
      ))}
      <td data-label="Validación" className={celda} style={borde}>
        <MandatarioValidacionEtiqueta signer={{ identityStatus: signer.identityStatus ?? "none" }} />
      </td>
      <td data-label="Organismos" className={celda} style={borde}>
        {signer.offices.length === 0 ? (
          <span>{signer.identityApproved ? "—" : "Aún no firma."}</span>
        ) : (
          <ul className="space-y-1">
            {signer.offices.map((o) => (
              <li key={o.transitOfficeId}>
                <span className="font-semibold">{o.transitOfficeName}</span>
                <span className="block text-muted-foreground">
                  {describirFirmaFlit(signer.identityApproved, o.signer)}
                </span>
              </li>
            ))}
          </ul>
        )}
      </td>
      <td data-label="Acciones" className={`rounded-r-xl border-r text-right ${celda}`} style={borde}>
        <span className="text-muted-foreground">Solo lectura</span>
      </td>
    </tr>
  );
}
