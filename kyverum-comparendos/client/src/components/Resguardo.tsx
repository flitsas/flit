import { Component, type ReactNode } from "react";

/**
 * Si una pantalla falla al dibujarse, se muestra un aviso en su lugar y el resto de la plataforma sigue en pie:
 * la barra de navegación no desaparece y se puede ir a otra parte.
 */
export class Resguardo extends Component<{ children: ReactNode; ruta: string }, { fallo: boolean }> {
  state = { fallo: false };
  static getDerivedStateFromError() { return { fallo: true }; }
  componentDidUpdate(previo: { ruta: string }) { if (previo.ruta !== this.props.ruta && this.state.fallo) this.setState({ fallo: false }); }
  componentDidCatch(error: Error) { console.warn("[pantalla] no se pudo mostrar:", error.name); }
  render() {
    if (!this.state.fallo) return this.props.children;
    return (
      <section className="panel" role="alert">
        <h1>No fue posible mostrar esta pantalla</h1>
        <p className="panel__lead">Revisa la dirección o los filtros, o vuelve al tablero. Si se repite, recarga la página.</p>
      </section>
    );
  }
}
