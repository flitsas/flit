"use client";

import { useCallback, useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { Modal } from "@flit/ui/Modal";
import { StatusBadge, type StatusTone } from "@flit/ui/StatusBadge";
import { useToast } from "@/components/Toast";
import { apiFetch, ApiError } from "@/lib/api";
import { CAMPO, Campo, fecha } from "./utiles";

interface InspeccionData {
  estadoGeneral: string;
  frenos: string;
  frenosNota?: string | null;
  neumaticos: string;
  neumaticosNota?: string | null;
  observaciones?: string | null;
}

interface ExtensionesFicha {
  placa: string;
  inspeccion: { id: string; fecha: string; datos: InspeccionData } | null;
  resenas: { id: string; fecha: string; datos: { concesionario?: string | null; titulo: string; observacion: string } }[];
  fotos: { id: string; fecha: string; datos: { url: string; etiqueta: string; descripcion?: string | null } }[];
  datosManuales: { id: string; fecha: string; origen: "manual"; campo: string; valor: string; justificacion: string }[];
}

const tonoEstado = (e?: string): StatusTone =>
  e === "optimo" ? "success" : e === "critico" ? "danger" : e === "atencion" ? "warning" : "neutral";

/** Pestaña de Inspección Técnica (Frenos/Neumáticos), Fotografías, Concesionarios/Reseñas y Datos Manuales con justificación (§2.9, §3.2, §3.7). */
export function FichaExtensionesTab({ placa, puedeGestionar }: { placa: string; puedeGestionar: boolean }) {
  const toast = useToast();
  const [ext, setExt] = useState<ExtensionesFicha | null>(null);
  const [ver, setVer] = useState(0);
  const [modal, setModal] = useState<"inspeccion" | "resena" | "foto" | "manual" | null>(null);
  const [ocupado, setOcupado] = useState(false);

  // Formularios
  const [estGen, setEstGen] = useState("optimo");
  const [frenos, setFrenos] = useState("optimo");
  const [frenosNota, setFrenosNota] = useState("");
  const [neumaticos, setNeumaticos] = useState("optimo");
  const [neumaticosNota, setNeumaticosNota] = useState("");
  const [obsInsp, setObsInsp] = useState("");

  const [concesionario, setConcesionario] = useState("");
  const [tituloRes, setTituloRes] = useState("");
  const [obsRes, setObsRes] = useState("");

  const [fotoUrl, setFotoUrl] = useState("");
  const [fotoArchivo, setFotoArchivo] = useState<File | null>(null);
  const [fotoEtiq, setFotoEtiq] = useState("frontal");
  const [fotoDesc, setFotoDesc] = useState("");

  const [campoMan, setCampoMan] = useState("");
  const [valorMan, setValorMan] = useState("");
  const [justMan, setJustMan] = useState("");

  const recargar = useCallback(() => setVer((v) => v + 1), []);

  useEffect(() => {
    const control = new AbortController();
    apiFetch<ExtensionesFicha>(`/activos/vehiculos/${encodeURIComponent(placa)}/extensiones`, { signal: control.signal })
      .then((d) => {
        setExt(d);
        if (d.inspeccion?.datos) {
          setEstGen(d.inspeccion.datos.estadoGeneral);
          setFrenos(d.inspeccion.datos.frenos);
          setFrenosNota(d.inspeccion.datos.frenosNota ?? "");
          setNeumaticos(d.inspeccion.datos.neumaticos);
          setNeumaticosNota(d.inspeccion.datos.neumaticosNota ?? "");
          setObsInsp(d.inspeccion.datos.observaciones ?? "");
        }
      })
      .catch(() => undefined);
    return () => control.abort();
  }, [placa, ver]);

  const enviar = async (ruta: string, method: "PUT" | "POST", body: unknown, okMsg: string) => {
    setOcupado(true);
    try {
      await apiFetch(ruta, { method, body });
      toast.show(okMsg);
      setModal(null);
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo guardar.", "error");
    } finally {
      setOcupado(false);
    }
  };

  const comprimirImagenInline = (file: File): Promise<string> =>
    new Promise((resolve, reject) => {
      const lector = new FileReader();
      lector.onerror = () => reject(new Error("No se pudo leer la imagen."));
      lector.onload = () => {
        const img = new Image();
        img.onerror = () => reject(new Error("Archivo de imagen inválido."));
        img.onload = () => {
          const max = 960;
          const escala = Math.min(1, max / Math.max(img.width, img.height, 1));
          const canvas = document.createElement("canvas");
          canvas.width = Math.max(1, Math.round(img.width * escala));
          canvas.height = Math.max(1, Math.round(img.height * escala));
          const ctx = canvas.getContext("2d");
          if (!ctx) {
            resolve(String(lector.result));
            return;
          }
          ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
          resolve(canvas.toDataURL("image/jpeg", 0.82));
        };
        img.src = String(lector.result);
      };
      lector.readAsDataURL(file);
    });

  const subirYAsociarFoto = async () => {
    setOcupado(true);
    try {
      let urlFinal = fotoUrl.trim();
      let fileId: string | undefined;

      if (fotoArchivo) {
        const pre = await apiFetch<{
          modo: "minio" | "inline";
          fileId?: string;
          presignedUrl?: { url: string; method?: string; fields?: Record<string, string> };
        }>(`/activos/vehiculos/${encodeURIComponent(placa)}/fotos/presigned-upload`, {
          method: "POST",
          body: { filename: fotoArchivo.name, etiqueta: fotoEtiq },
        });

        if (pre.modo === "minio" && pre.presignedUrl?.url && pre.fileId) {
          const metodo = (pre.presignedUrl.method ?? "POST").toUpperCase();
          if (metodo === "PUT") {
            const up = await fetch(pre.presignedUrl.url, { method: "PUT", body: fotoArchivo, headers: { "Content-Type": fotoArchivo.type || "image/jpeg" } });
            if (!up.ok) throw new Error("Falló la subida directa a MinIO.");
          } else {
            const fd = new FormData();
            for (const [k, v] of Object.entries(pre.presignedUrl.fields ?? {})) fd.append(k, v);
            fd.append("file", fotoArchivo);
            const up = await fetch(pre.presignedUrl.url, { method: "POST", body: fd });
            if (!up.ok) throw new Error("Falló la subida multipart a MinIO.");
          }
          fileId = pre.fileId;
          urlFinal = pre.presignedUrl.url;
        } else {
          urlFinal = await comprimirImagenInline(fotoArchivo);
        }
      }

      if (!urlFinal && !fileId) {
        toast.show("Selecciona un archivo de fotografía o ingresa una URL válida.", "error");
        return;
      }

      await apiFetch(`/activos/vehiculos/${encodeURIComponent(placa)}/fotos`, {
        method: "POST",
        body: { url: urlFinal, fileId, etiqueta: fotoEtiq, descripcion: fotoDesc },
      });
      toast.show("Fotografía cargada en la Ficha 360°.");
      setFotoArchivo(null);
      setFotoUrl("");
      setFotoDesc("");
      setModal(null);
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo subir la fotografía.", "error");
    } finally {
      setOcupado(false);
    }
  };

  if (!ext) return <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando inspección y extensiones 360°…</p>;

  return (
    <div className="flex w-full flex-col gap-5">
      <div className="grid gap-5 lg:grid-cols-2">
        {/* Inspección técnica: Frenos y Neumáticos */}
        <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="flex items-center justify-between gap-2">
            <h2 className="text-sm font-semibold">Estado Técnico · Frenos y Neumáticos</h2>
            {puedeGestionar && <Button size="sm" variant="secondary" onClick={() => setModal("inspeccion")}>Registrar inspección</Button>}
          </div>
          {!ext.inspeccion ? (
            <EstadoVacio titulo="Sin inspección técnica registrada" mensaje="Registra el estado general, frenos y neumáticos del vehículo." nivelTitulo={3} />
          ) : (
            <dl className="grid gap-3 text-xs sm:grid-cols-3">
              <div>
                <dt className="text-[color:var(--di-text-tertiary)]">Estado general</dt>
                <dd className="mt-1"><StatusBadge tone={tonoEstado(ext.inspeccion.datos.estadoGeneral)} label={ext.inspeccion.datos.estadoGeneral} /></dd>
              </div>
              <div>
                <dt className="text-[color:var(--di-text-tertiary)]">Frenos</dt>
                <dd className="mt-1 flex flex-col gap-1">
                  <StatusBadge tone={tonoEstado(ext.inspeccion.datos.frenos)} label={ext.inspeccion.datos.frenos} />
                  {ext.inspeccion.datos.frenosNota && <span className="text-[color:var(--di-text-secondary)]">{ext.inspeccion.datos.frenosNota}</span>}
                </dd>
              </div>
              <div>
                <dt className="text-[color:var(--di-text-tertiary)]">Neumáticos</dt>
                <dd className="mt-1 flex flex-col gap-1">
                  <StatusBadge tone={tonoEstado(ext.inspeccion.datos.neumaticos)} label={ext.inspeccion.datos.neumaticos} />
                  {ext.inspeccion.datos.neumaticosNota && <span className="text-[color:var(--di-text-secondary)]">{ext.inspeccion.datos.neumaticosNota}</span>}
                </dd>
              </div>
              {ext.inspeccion.datos.observaciones && (
                <div className="sm:col-span-3">
                  <dt className="text-[color:var(--di-text-tertiary)]">Observaciones ({fecha(ext.inspeccion.fecha.slice(0, 10))})</dt>
                  <dd className="mt-0.5 text-[color:var(--di-text-primary)]">{ext.inspeccion.datos.observaciones}</dd>
                </div>
              )}
            </dl>
          )}
        </section>

        {/* Datos manuales con justificación obligatoria */}
        <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="flex items-center justify-between gap-2">
            <h2 className="text-sm font-semibold">Información Manual (con justificación)</h2>
            {puedeGestionar && <Button size="sm" variant="secondary" onClick={() => setModal("manual")}>+ Agregar dato manual</Button>}
          </div>
          {ext.datosManuales.length === 0 ? (
            <EstadoVacio titulo="Sin datos manuales" mensaje="Todos los datos actuales provienen de consulta automática. Aquí puedes incorporar datos manuales explicando el motivo." nivelTitulo={3} />
          ) : (
            <ul className="divide-y divide-[color:var(--di-divider)] text-xs">
              {ext.datosManuales.map((dm) => (
                <li key={dm.id} className="flex flex-col gap-1 py-2.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <span className="font-semibold">{dm.campo}: {dm.valor}</span>
                    <StatusBadge tone="warning" label="Manual" />
                  </div>
                  <p className="text-[color:var(--di-text-secondary)]">Justificación: {dm.justificacion} · {fecha(dm.fecha.slice(0, 10))}</p>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      <div className="grid gap-5 lg:grid-cols-2">
        {/* Fotografías del vehículo */}
        <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="flex items-center justify-between gap-2">
            <h2 className="text-sm font-semibold">Fotografías del vehículo ({ext.fotos.length})</h2>
            {puedeGestionar && <Button size="sm" variant="secondary" onClick={() => setModal("foto")}>+ Asociar fotografía</Button>}
          </div>
          {ext.fotos.length === 0 ? (
            <EstadoVacio titulo="Sin fotografías" mensaje="Asocia fotografías del vehículo (frontal, lateral, trasera o interior) para su Ficha 360°." nivelTitulo={3} />
          ) : (
            <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">
              {ext.fotos.map((f) => (
                <figure key={f.id} className="overflow-hidden rounded-[9px] border border-[color:var(--di-divider)] bg-[var(--di-surface)]">
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img src={f.datos.url} alt={f.datos.descripcion ?? f.datos.etiqueta} className="h-28 w-full object-cover" />
                  <figcaption className="p-2 text-[11px]">
                    <span className="font-semibold capitalize">{f.datos.etiqueta}</span>
                    {f.datos.descripcion && <p className="truncate text-[color:var(--di-text-tertiary)]">{f.datos.descripcion}</p>}
                  </figcaption>
                </figure>
              ))}
            </div>
          )}
        </section>

        {/* Concesionarios y Reseñas */}
        <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
          <div className="flex items-center justify-between gap-2">
            <h2 className="text-sm font-semibold">Concesionarios, Reseñas y Observaciones ({ext.resenas.length})</h2>
            {puedeGestionar && <Button size="sm" variant="secondary" onClick={() => setModal("resena")}>+ Nueva reseña</Button>}
          </div>
          {ext.resenas.length === 0 ? (
            <EstadoVacio titulo="Sin reseñas registradas" mensaje="Agrega concesionarios, reseñas operativas u observaciones complementarias del vehículo." nivelTitulo={3} />
          ) : (
            <ul className="divide-y divide-[color:var(--di-divider)] text-xs">
              {ext.resenas.map((r) => (
                <li key={r.id} className="flex flex-col gap-1 py-2.5">
                  <div className="flex items-center justify-between gap-2">
                    <span className="font-semibold">{r.datos.titulo}</span>
                    <span className="text-[color:var(--di-text-tertiary)]">{fecha(r.fecha.slice(0, 10))}</span>
                  </div>
                  {r.datos.concesionario && <span className="text-[11px] font-medium text-[color:var(--di-text-secondary)]">Concesionario: {r.datos.concesionario}</span>}
                  <p className="text-[color:var(--di-text-secondary)]">{r.datos.observacion}</p>
                </li>
              ))}
            </ul>
          )}
        </section>
      </div>

      {modal === "inspeccion" && (
        <Modal
          open
          onClose={() => setModal(null)}
          title="Registrar inspección técnica"
          size="md"
          busy={ocupado}
          footer={
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => setModal(null)} disabled={ocupado}>Cancelar</Button>
              <Button cargando={ocupado} onClick={() => void enviar(`/activos/vehiculos/${encodeURIComponent(placa)}/inspeccion`, "PUT", { estadoGeneral: estGen, frenos, frenosNota, neumaticos, neumaticosNota, observaciones: obsInsp }, "Inspección guardada.")}>
                Guardar
              </Button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <Campo etiqueta="Estado técnico general">
              <select className={CAMPO} value={estGen} onChange={(e) => setEstGen(e.target.value)}>
                <option value="optimo">Óptimo</option><option value="atencion">Requiere atención</option><option value="critico">Crítico</option>
              </select>
            </Campo>
            <Campo etiqueta="Estado de frenos">
              <select className={CAMPO} value={frenos} onChange={(e) => setFrenos(e.target.value)}>
                <option value="optimo">Óptimo</option><option value="atencion">Desgaste / Atención</option><option value="critico">Crítico</option>
              </select>
            </Campo>
            <Campo etiqueta="Nota de frenos"><input className={CAMPO} value={frenosNota} onChange={(e) => setFrenosNota(e.target.value)} /></Campo>
            <Campo etiqueta="Estado de neumáticos">
              <select className={CAMPO} value={neumaticos} onChange={(e) => setNeumaticos(e.target.value)}>
                <option value="optimo">Óptimo</option><option value="atencion">Desgaste / Atención</option><option value="critico">Crítico</option>
              </select>
            </Campo>
            <Campo etiqueta="Nota de neumáticos"><input className={CAMPO} value={neumaticosNota} onChange={(e) => setNeumaticosNota(e.target.value)} /></Campo>
            <Campo etiqueta="Observaciones generales"><textarea className={CAMPO} rows={2} value={obsInsp} onChange={(e) => setObsInsp(e.target.value)} /></Campo>
          </div>
        </Modal>
      )}

      {modal === "resena" && (
        <Modal
          open
          onClose={() => setModal(null)}
          title="Nueva reseña / concesionario"
          size="md"
          busy={ocupado}
          footer={
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => setModal(null)} disabled={ocupado}>Cancelar</Button>
              <Button cargando={ocupado} onClick={() => void enviar(`/activos/vehiculos/${encodeURIComponent(placa)}/resenas`, "POST", { concesionario, titulo: tituloRes, observacion: obsRes }, "Reseña agregada.")}>
                Guardar
              </Button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <Campo etiqueta="Concesionario (opcional)"><input className={CAMPO} value={concesionario} onChange={(e) => setConcesionario(e.target.value)} /></Campo>
            <Campo etiqueta="Título"><input className={CAMPO} value={tituloRes} onChange={(e) => setTituloRes(e.target.value)} /></Campo>
            <Campo etiqueta="Observación"><textarea className={CAMPO} rows={3} value={obsRes} onChange={(e) => setObsRes(e.target.value)} /></Campo>
          </div>
        </Modal>
      )}

      {modal === "foto" && (
        <Modal
          open
          onClose={() => setModal(null)}
          title="Subir o asociar fotografía del vehículo"
          size="md"
          busy={ocupado}
          footer={
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => setModal(null)} disabled={ocupado}>Cancelar</Button>
              <Button cargando={ocupado} onClick={() => void subirYAsociarFoto()}>
                Guardar fotografía
              </Button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <Campo etiqueta="Subir imagen desde tu equipo o cámara (MinIO)">
              <input
                type="file"
                accept="image/*"
                onChange={(e) => setFotoArchivo(e.target.files?.[0] ?? null)}
                className="w-full rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface)] p-2 text-xs"
              />
            </Campo>
            <Campo etiqueta="O URL externa de imagen (opcional si subes archivo)">
              <input className={CAMPO} type="url" value={fotoUrl} onChange={(e) => setFotoUrl(e.target.value)} placeholder="https://…" />
            </Campo>
            <Campo etiqueta="Ángulo / Etiqueta">
              <select className={CAMPO} value={fotoEtiq} onChange={(e) => setFotoEtiq(e.target.value)}>
                <option value="frontal">Frontal</option><option value="lateral">Lateral</option><option value="trasera">Trasera</option><option value="interior">Interior</option><option value="dano">Daño / Detalle</option><option value="otro">Otro</option>
              </select>
            </Campo>
            <Campo etiqueta="Descripción (opcional)"><input className={CAMPO} value={fotoDesc} onChange={(e) => setFotoDesc(e.target.value)} /></Campo>
          </div>
        </Modal>
      )}

      {modal === "manual" && (
        <Modal
          open
          onClose={() => setModal(null)}
          title="Agregar dato manual con justificación"
          description="Todo dato ingresado manualmente queda marcado con el sello «Manual» y conserva trazabilidad de su justificación."
          size="md"
          busy={ocupado}
          footer={
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => setModal(null)} disabled={ocupado}>Cancelar</Button>
              <Button cargando={ocupado} onClick={() => void enviar(`/activos/vehiculos/${encodeURIComponent(placa)}/datos-manuales`, "PUT", { campo: campoMan, valor: valorMan, justificacion: justMan }, "Dato manual guardado.")}>
                Guardar dato
              </Button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <Campo etiqueta="Campo"><input className={CAMPO} value={campoMan} onChange={(e) => setCampoMan(e.target.value)} placeholder="Ej. Póliza todo riesgo, Concesionario entrega, Kilometraje verificado" /></Campo>
            <Campo etiqueta="Valor"><input className={CAMPO} value={valorMan} onChange={(e) => setValorMan(e.target.value)} /></Campo>
            <Campo etiqueta="Justificación obligatoria (10–300 caracteres)"><textarea className={CAMPO} rows={3} maxLength={300} value={justMan} onChange={(e) => setJustMan(e.target.value)} placeholder="Explica por qué se agrega o corrige manualmente este dato" /></Campo>
          </div>
        </Modal>
      )}
    </div>
  );
}
