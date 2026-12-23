"use client";

import { useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS, TEXTAREA_CLS } from "@/components/ui/estilos";
import { Interruptor } from "@/components/ui/Interruptor";
import { ApiError } from "@/lib/api";
import { cambioCanal, CORREOS_MAXIMO, datosDeCanal, erroresCanal, normalizarCanal, repartirCorreos } from "@/lib/canalOrganismo";
import { canalesDp, type CanalOrganismo, type CorreoOrganismo, type DatosCanalOrganismo } from "@/lib/cartasDp";
import { MEDIO_RADICACION, USO_CORREO_ORGANISMO } from "@/lib/etiquetas";
import { formatoFecha } from "@/lib/format/date";

/** Por dónde recibe peticiones un organismo y a qué correos se le escribe. Vale para las cartas de todas las empresas. */
export function EditarCanal({ canal, onCerrar, onGuardado }: { canal: CanalOrganismo; onCerrar: () => void; onGuardado: () => void }) {
  const [original] = useState(() => datosDeCanal(canal));
  const [f, setF] = useState<DatosCanalOrganismo>(original);
  const [ocupado, setOcupado] = useState(false);
  const [intentos, setIntentos] = useState(0);
  const [error, setError] = useState<{ mensaje: string; disponible: boolean } | null>(null);
  const errores = erroresCanal(f);
  const porCorreo = f.canal === "Correo";
  const { destino, copia, sobran } = repartirCorreos(f.correos);
  const cambiado = cambioCanal(original, f);

  const texto = (clave: "enlacePortal" | "instrucciones" | "sitioOficial" | "nombreOficial" | "direccion") => ({
    value: f[clave] ?? "",
    onChange: (e: { target: { value: string } }) => setF({ ...f, [clave]: e.target.value }),
  });
  const correo = (i: number, c: Partial<CorreoOrganismo>) => setF({ ...f, correos: f.correos.map((x, j) => (j === i ? { ...x, ...c } : x)) });

  const guardar = async () => {
    setIntentos((n) => n + 1);
    if (errores.length > 0) return;
    setOcupado(true);
    setError(null);
    try {
      await canalesDp.guardar(canal.organismoId, normalizarCanal(f));
      onGuardado();
    } catch (e) {
      setError(e instanceof ApiError ? { mensaje: e.message, disponible: e.status !== 501 } : { mensaje: "No se pudo guardar: se perdió la conexión. Inténtalo de nuevo.", disponible: true });
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal
      icono="banco"
      open
      onClose={onCerrar}
      busy={ocupado}
      size="2xl"
      title={canal.organismo}
      description={[`Código ${canal.codigo}`, [canal.municipio, canal.departamento].filter(Boolean).join(", ")].filter(Boolean).join(" · ")}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={guardar} disabled={ocupado || !cambiado || error?.disponible === false}>
            {ocupado ? "Guardando…" : "Guardar"}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-4">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className={ETIQUETA_CLS}>
            Por dónde recibe peticiones
            <select className={INPUT_CLS} value={f.canal} onChange={(e) => setF({ ...f, canal: e.target.value })}>
              {Object.entries(MEDIO_RADICACION).map(([valor, nombre]) => (
                <option key={valor} value={valor}>
                  {nombre}
                </option>
              ))}
            </select>
          </label>
          <label className={ETIQUETA_CLS}>
            Enlace del portal
            <input className={INPUT_CLS} type="url" inputMode="url" placeholder="https://" autoComplete="off" {...texto("enlacePortal")} />
          </label>
        </div>
        {!porCorreo && <p className="text-sm text-muted-foreground">FLIT no le escribe a este organismo: arma el PDF y la gestora lo radica. Los correos quedan guardados por si cambia.</p>}

        <fieldset className="flex min-w-0 flex-col gap-2">
          <legend className="mb-1 text-sm font-semibold">Correos del organismo</legend>
          {f.correos.length === 0 && <p className="text-sm text-muted-foreground">No hay correos en el directorio.</p>}
          {f.correos.map((c, i) => (
            <div key={i} className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-2 max-sm:border-b max-sm:border-border max-sm:pb-2 sm:grid-cols-[minmax(0,1fr)_15rem_auto]">
              <input className={INPUT_CLS} type="email" inputMode="email" autoComplete="off" aria-label={`Correo ${i + 1}`} value={c.correo} onChange={(e) => correo(i, { correo: e.target.value })} />
              <select className={`${INPUT_CLS} max-sm:order-last max-sm:col-span-2`} aria-label={`Para qué usa el correo ${i + 1}`} value={c.uso} onChange={(e) => correo(i, { uso: e.target.value })}>
                {Object.entries(USO_CORREO_ORGANISMO).map(([valor, nombre]) => (
                  <option key={valor} value={valor}>
                    {nombre}
                  </option>
                ))}
              </select>
              <button type="button" className="inline-flex h-10 w-10 items-center justify-center text-destructive hover:text-destructive/80" aria-label={`Quitar el correo ${c.correo || i + 1}`} onClick={() => setF({ ...f, correos: f.correos.filter((_, j) => j !== i) })}>
                <Icono nombre="papelera" className="h-4 w-4" />
              </button>
            </div>
          ))}
          {f.correos.length < CORREOS_MAXIMO && (
            <button type="button" className={`${controlCls(false)} self-start`} onClick={() => setF({ ...f, correos: [...f.correos, { correo: "", uso: "Peticiones" }] })}>
              <Icono nombre="mas" className="h-3.5 w-3.5" />
              Agregar correo
            </button>
          )}
          {porCorreo && (
            <p className="text-sm" role="status">
              {destino.length > 0 ? (
                <>
                  La carta sale a <span className="wrap-anywhere font-semibold">{destino.join(", ")}</span>
                  {copia.length > 0 && (
                    <>
                      , con copia a <span className="wrap-anywhere">{copia.join(", ")}</span>
                    </>
                  )}
                  .{sobran > 0 && ` ${sobran === 1 ? "Un correo más no recibe" : `Otros ${sobran} no reciben`} copia: van hasta seis.`}
                </>
              ) : (
                "Falta un correo de peticiones: la carta sale al de radicación del catálogo. Si el organismo no tiene ninguno que las reciba, no se puede guardar."
              )}
            </p>
          )}
        </fieldset>

        <label className={ETIQUETA_CLS}>
          Instrucciones para la gestora
          <textarea className={TEXTAREA_CLS} rows={3} maxLength={1000} placeholder="Por ejemplo: crea una petición de tipo «Tránsito» y adjunta el PDF" {...texto("instrucciones")} />
        </label>
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className={ETIQUETA_CLS}>
            Nombre oficial (así sale en la carta)
            <input className={INPUT_CLS} maxLength={200} autoComplete="off" placeholder={canal.organismo} {...texto("nombreOficial")} />
          </label>
          <label className={ETIQUETA_CLS}>
            Dirección (así sale en la carta)
            <input className={INPUT_CLS} maxLength={200} autoComplete="off" {...texto("direccion")} />
          </label>
          <label className={`${ETIQUETA_CLS} sm:col-span-2`}>
            Sitio oficial
            <input className={INPUT_CLS} type="url" inputMode="url" placeholder="https://" autoComplete="off" {...texto("sitioOficial")} />
          </label>
        </div>
        <Interruptor
          activo={f.comprobado}
          onCambio={(comprobado) => setF({ ...f, comprobado })}
          etiqueta="Datos comprobados"
          ayuda={
            canal.comprobadoEn && f.comprobado
              ? `Se comprobaron el ${formatoFecha(canal.comprobadoEn)}.`
              : "Actívalo solo si alguien verificó con el organismo por dónde recibe peticiones. Sin comprobar, se avisa antes de enviar cada carta."
          }
        />
        {intentos > 0 && errores.length > 0 && (
          <AvisoVisible vez={intentos}>
            <InlineAlert tone="warning" compact>
              <span className="wrap-anywhere">{errores.join(" ")}</span>
            </InlineAlert>
          </AvisoVisible>
        )}
        {error && (
          <AvisoVisible>
            <InlineAlert tone="error" compact>
              <span className="break-words">{error.mensaje}</span>
            </InlineAlert>
          </AvisoVisible>
        )}
      </div>
    </Modal>
  );
}
