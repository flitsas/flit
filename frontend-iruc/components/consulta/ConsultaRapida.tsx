"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { consulta as consultaPorDefecto } from "@/lib/consulta/muestra";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";
import type { Cupo, ServicioHabilitado } from "@/lib/consulta/tipos";
import { formatearNumero } from "@/lib/formato";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";

type Salida = { tipo: "ok"; resumen: string } | { tipo: "fallo-proveedor" } | { tipo: "error" } | null;

/** Consulta rápida: servicio habilitado, dato a consultar y botón de consulta. Sin cupo la consulta queda bloqueada. */
export function ConsultaRapida({ repo = consultaPorDefecto }: { repo?: ConsultaRepositorio }) {
  const idDato = useId();
  const [servicios, setServicios] = useState<ServicioHabilitado[]>([]);
  const [cupo, setCupo] = useState<Cupo | null>(null);
  const [carga, setCarga] = useState<"cargando" | "listo" | "error">("cargando");
  const [intento, setIntento] = useState(0);
  const [servicioId, setServicioId] = useState("");
  const [dato, setDato] = useState("");
  const [falta, setFalta] = useState<string | null>(null);
  const [consultando, setConsultando] = useState(false);
  const [salida, setSalida] = useState<Salida>(null);

  useEffect(() => {
    let vigente = true;
    Promise.all([repo.servicios(), repo.cupo()])
      .then(([s, c]) => {
        if (!vigente) return;
        setServicios(s);
        setCupo(c);
        setCarga("listo");
      })
      .catch(() => vigente && setCarga("error"));
    return () => {
      vigente = false;
    };
  }, [repo, intento]);

  const reintentarCarga = useCallback(() => {
    setCarga("cargando");
    setIntento((n) => n + 1);
  }, []);

  const opciones = useMemo(() => servicios.map((s) => ({ value: s.id, label: s.nombre })), [servicios]);
  const servicio = servicios.find((s) => s.id === servicioId);
  const agotado = cupo !== null && cupo.usado >= cupo.total;

  const consultar = async () => {
    setSalida(null);
    if (!servicio) return setFalta("Elige el servicio que vas a consultar.");
    if (!dato.trim()) return setFalta(`Escribe el dato a consultar (${servicio.campo.toLowerCase()}).`);
    setFalta(null);
    setConsultando(true);
    try {
      const r = await repo.consultar(servicio.id, dato.trim());
      setCupo(r.cupo);
      if (r.estado === "ok") {
        setSalida({ tipo: "ok", resumen: r.resumen });
        setDato("");
      } else if (r.estado === "fallo-proveedor") {
        setSalida({ tipo: "fallo-proveedor" });
      }
    } catch {
      setSalida({ tipo: "error" });
    } finally {
      setConsultando(false);
    }
  };

  const status: UiStatus = carga === "cargando" ? "loading" : carga === "error" ? "error" : "ready";

  return (
    <section aria-labelledby="titulo-consulta" className="flex flex-col gap-4">
      <CabeceraModulo
        as="section"
        tituloId="titulo-consulta"
        aria-labelledby="titulo-consulta"
        titulo="Consulta rápida"
        descripcion="Consulta uno de tus servicios habilitados"
        icono="consulta-placa"
      />

      <UiStateBoundary status={status} errorMessage="No se pudo cargar la consulta." onRetry={reintentarCarga}>
        {servicios.length === 0 ? (
          <EstadoVacio titulo="No tienes servicios habilitados" mensaje="Cuando se habilite un servicio para tu compañía, podrás consultarlo aquí." />
        ) : (
          <form
            noValidate
            className="flex max-w-xl flex-col gap-4"
            onSubmit={(ev) => {
              ev.preventDefault();
              void consultar();
            }}
          >
            {cupo ? (
              <p className="text-sm text-[color:var(--di-text-primary)]" data-testid="cupo">
                Cupo usado: <strong>{formatearNumero(cupo.usado)}</strong> de {formatearNumero(cupo.total)} consultas
              </p>
            ) : null}

            {agotado ? (
              <InlineAlert tone="warning" title="Cupo agotado">
                Llegaste al límite de consultas de tu plan. Comunícate con operaciones para ampliarlo.
              </InlineAlert>
            ) : null}
            {salida?.tipo === "fallo-proveedor" ? (
              <InlineAlert tone="error" title="El proveedor no respondió">
                La consulta no se pudo completar y no se descontó de tu cupo. Intenta de nuevo en unos minutos.
              </InlineAlert>
            ) : null}
            {salida?.tipo === "error" ? <InlineAlert tone="error">No se pudo realizar la consulta. Intenta de nuevo.</InlineAlert> : null}
            {salida?.tipo === "ok" ? (
              <InlineAlert tone="success" title="Consulta exitosa">
                {salida.resumen}
              </InlineAlert>
            ) : null}

            <SearchableSelect
              label="Servicio"
              options={opciones}
              value={servicioId}
              placeholder="Elige un servicio"
              onChange={(v) => {
                setServicioId(v);
                setFalta(null);
                setSalida(null);
              }}
            />
            <div className="flex flex-col gap-1">
              <label htmlFor={idDato} className={WIZARD_LABEL}>
                {servicio ? servicio.campo : "Dato a consultar"}
              </label>
              <input
                id={idDato}
                className={WIZARD_INPUT}
                value={dato}
                autoComplete="off"
                disabled={agotado}
                aria-invalid={falta ? true : undefined}
                aria-describedby={falta ? `${idDato}-error` : undefined}
                onChange={(e) => {
                  setDato(e.target.value);
                  setFalta(null);
                }}
              />
              {falta ? (
                <span id={`${idDato}-error`} role="alert" className="text-xs font-medium text-flit-alert">
                  {falta}
                </span>
              ) : null}
            </div>
            <div>
              <Button type="submit" variant="primary" disabled={agotado} cargando={consultando}>
                Consultar
              </Button>
            </div>
          </form>
        )}
      </UiStateBoundary>
    </section>
  );
}
