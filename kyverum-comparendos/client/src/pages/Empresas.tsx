import { useState, type FormEvent, type CSSProperties } from "react";
import { useLocation } from "wouter";
import { Confirmar, Modal, Notice } from "../components/ui";
import { empresaElegida, formatNumber, trpc, type Me } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";

function NuevaEmpresa({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [nit, setNit] = useState("");
  const [nombre, setNombre] = useState("");
  const [error, setError] = useState("");
  const create = trpc.empresas.create.useMutation({
    onSuccess: async () => { await utils.empresas.invalidate(); onClose(); },
    onError: failure => setError(failure.message),
  });
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); create.mutate({ nit, nombre }); };
  return (
    <Modal title="Crear empresa" lead="Cada empresa tiene su propia flota, sus comparendos y sus usuarios, separados de las demás." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>NIT</span>
          <input value={nit} onChange={event => setNit(event.target.value)} inputMode="numeric" maxLength={16} required autoFocus autoComplete="off" />
          <small>Solo números, sin dígito de verificación.</small>
        </label>
        <label className="field">
          <span>Nombre o razón social</span>
          <input value={nombre} onChange={event => setNombre(event.target.value)} minLength={2} maxLength={160} required autoComplete="off" />
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={create.isPending}>{create.isPending ? "Guardando" : "Crear empresa"}</button>
        </div>
      </form>
    </Modal>
  );
}

export function Empresas({ me }: { me: Me }) {
  const utils = trpc.useUtils();
  const [, navigate] = useLocation();
  const list = trpc.empresas.list.useQuery();
  const [creating, setCreating] = useState(false);
  const cambiando = useEnCurso((v: { id: number }) => v.id);
  const [error, setError] = useState("");
  const update = trpc.empresas.update.useMutation({ onMutate: variables => { setError(""); cambiando.empezar(variables); }, onSettled: cambiando.terminar, onSuccess: () => utils.empresas.invalidate(), onError: failure => setError(failure.message) });
  // Abrir una empresa la deja como la empresa activa y lleva a la sección elegida.
  const abrir = async (id: number, destino: string) => { empresaElegida.set(id); await utils.invalidate(); navigate(destino); };

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/empresas.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Plataforma</p>
          <h1>Empresas</h1>
        </div>
        <button className="button button--primary" type="button" onClick={() => setCreating(true)}>Crear empresa</button>
      </div>

      {error && <Notice tone="error">{error}</Notice>}
      {list.isLoading ? (
        <p className="panel" role="status">Cargando empresas</p>
      ) : list.isError ? (
        <p className="panel" role="alert">No fue posible cargar las empresas. {list.error.message}</p>
      ) : (
        <div className="companies">
          {list.data!.map(item => (
            <article key={item.id} className={`company${item.id === me.empresa?.id ? " is-on" : ""}`}>
              <header>
                <h2>{item.nombre}</h2>
                <p>NIT {item.nit}{!item.activa && " · Inactiva"}{item.id === me.empresa?.id && " · La estás viendo"}</p>
              </header>
              {/* Una empresa inactiva no se puede abrir: la plataforma mostraría otra en su lugar. Sus cifras quedan a la vista, sin enlace. */}
              {item.activa ? (
                <div className="company__figures">
                  <button type="button" onClick={() => abrir(item.id, "/flota?ver=vehiculos")}><strong>{formatNumber(item.vehiculos)}</strong><span>Vehículos</span></button>
                  <button type="button" onClick={() => abrir(item.id, "/flota")}><strong>{formatNumber(item.cartera)}</strong><span>Pendientes</span></button>
                  <button type="button" onClick={() => abrir(item.id, "/comparendos")}><strong>{formatNumber(item.comparendos)}</strong><span>Con derecho de petición enviado</span></button>
                  <button type="button" onClick={() => abrir(item.id, `/usuarios?empresa=${item.id}`)} title="Cuentas creadas para esta empresa. Las cuentas de la plataforma también la ven y no se cuentan aquí."><strong>{formatNumber(item.usuarios)}</strong><span>{item.usuarios === 1 ? "Cuenta propia" : "Cuentas propias"}</span></button>
                </div>
              ) : (
                <dl className="company__figures">
                  <div><dt>Vehículos</dt><dd>{formatNumber(item.vehiculos)}</dd></div>
                  <div><dt>Pendientes</dt><dd>{formatNumber(item.cartera)}</dd></div>
                  <div><dt>Con derecho de petición enviado</dt><dd>{formatNumber(item.comparendos)}</dd></div>
                  <div><dt>{item.usuarios === 1 ? "Cuenta propia" : "Cuentas propias"}</dt><dd>{formatNumber(item.usuarios)}</dd></div>
                </dl>
              )}
              <footer>
                {item.activa
                  ? <button className="button button--primary button--small" type="button" onClick={() => abrir(item.id, "/")}>Abrir tablero</button>
                  : <small className="company__note">Inactiva: actívala para abrir su tablero.</small>}
                {item.activa
                  ? <Confirmar peligro className="link" pregunta="Sus cuentas dejarán de entrar y no se verificará su flota." si="Sí, desactivar" disabled={cambiando.esta(item.id)} onConfirm={() => update.mutate({ id: item.id, activa: false })}>Desactivar</Confirmar>
                  : <button className="link" type="button" disabled={cambiando.esta(item.id)} onClick={() => update.mutate({ id: item.id, activa: true })}>Activar</button>}
              </footer>
            </article>
          ))}
        </div>
      )}
      {creating && <NuevaEmpresa onClose={() => setCreating(false)} />}
    </section>
  );
}
