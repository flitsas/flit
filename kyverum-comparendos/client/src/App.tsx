import { Redirect, Route, Switch } from "wouter";
import { canManageUsers } from "@shared/roles";
import { Shell } from "./components/Shell";
import { trpc } from "./lib/trpc";
import { Activos } from "./pages/Activos";
import { FichaVehiculo } from "./pages/activos/Ficha";
import { Aprobaciones } from "./pages/Aprobaciones";
import { Autoridades } from "./pages/Autoridades";
import { ChangePassword } from "./pages/ChangePassword";
import { Comparendo } from "./pages/Comparendo";
import { Comparendos } from "./pages/Comparendos";
import { Conductores } from "./pages/Conductores";
import { Impuestos } from "./pages/Impuestos";
import { Tablero } from "./pages/Tablero";
import { Traslados } from "./pages/Traslados";
import { Empresas } from "./pages/Empresas";
import { Estadisticas } from "./pages/Estadisticas";
import { Flota } from "./pages/Flota";
import { Integraciones } from "./pages/Integraciones";
import { FichaCartera } from "./pages/FichaCartera";
import { Fundamento } from "./pages/Fundamento";
import { Login } from "./pages/Login";
import { Pagos } from "./pages/Pagos";
import { Pesv } from "./pages/Pesv";
import { Peticiones } from "./pages/Peticiones";
import { Plantilla } from "./pages/Plantilla";
import { PortalLocatario } from "./pages/PortalLocatario";
import { Puntos } from "./pages/Puntos";
import { Recobro } from "./pages/Recobro";
import { Users } from "./pages/Users";

export function App() {
  // El portal del locatario es público: no espera ni depende de una sesión.
  const portal = /^\/locatario\/([^/?#]+)$/.exec(window.location.pathname);
  if (portal) return <PortalLocatario token={decodeURIComponent(portal[1])} />;
  return <Plataforma />;
}

function Plataforma() {
  const me = trpc.auth.me.useQuery();

  if (me.isLoading) {
    return <p className="splash" role="status">Cargando</p>;
  }
  if (me.isError) {
    return (
      <div className="splash">
        <p role="alert">No fue posible conectar con la plataforma.</p>
        <button className="button button--primary" type="button" onClick={() => me.refetch()}>Reintentar</button>
      </div>
    );
  }
  const user = me.data ?? null;

  return (
    <Switch>
      <Route path="/ingresar">{user ? <Redirect to="/" /> : <Login />}</Route>
      <Route>
        {!user ? (
          <Redirect to="/ingresar" />
        ) : user.mustChangePassword ? (
          <ChangePassword forced />
        ) : (
          <Shell user={user}>
            <Switch>
              <Route path="/"><Tablero /></Route>
              <Route path="/comparendos"><Comparendos /></Route>
              <Route path="/pagos"><Pagos /></Route>
              <Route path="/estadisticas"><Estadisticas me={user} /></Route>
              <Route path="/flota"><Flota /></Route>
              <Route path="/activos"><Activos /></Route>
              <Route path="/pesv"><Pesv /></Route>
              <Route path="/activos/vehiculo/:placa">{params => <FichaVehiculo placa={decodeURIComponent(params.placa).toUpperCase()} />}</Route>
              <Route path="/conductores"><Conductores /></Route>
              <Route path="/impuestos"><Impuestos /></Route>
              <Route path="/flota/comparendo/:numero">{params => <FichaCartera numero={params.numero} />}</Route>
              <Route path="/empresas">{user.plataforma ? <Empresas me={user} /> : <Redirect to="/" />}</Route>
              <Route path="/peticiones"><Peticiones /></Route>
              <Route path="/recobro"><Recobro /></Route>
              <Route path="/puntos"><Puntos /></Route>
              <Route path="/cambio-de-infractor"><Traslados /></Route>
              <Route path="/plantilla"><Plantilla /></Route>
              <Route path="/secretarias"><Autoridades /></Route>
              <Route path="/aprobaciones"><Aprobaciones /></Route>
              <Route path="/integraciones">{canManageUsers(user.role) ? <Integraciones /> : <Redirect to="/" />}</Route>
              <Route path="/fundamento"><Fundamento /></Route>
              <Route path="/comparendos/:id">{params => <Comparendo id={Number(params.id)} />}</Route>
              <Route path="/cambiar-clave"><ChangePassword /></Route>
              <Route path="/usuarios">{canManageUsers(user.role) ? <Users me={user} /> : <Redirect to="/" />}</Route>
              <Route>
                <section className="panel">
                  <h1>Esta página no existe</h1>
                  <p className="panel__lead">Revisa la dirección o vuelve al inicio.</p>
                </section>
              </Route>
            </Switch>
          </Shell>
        )}
      </Route>
    </Switch>
  );
}
