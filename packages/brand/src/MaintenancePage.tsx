// Pantalla de mantenimiento con la marca FLIT para los dominios de red (ver `isNetworkMaintenance`). Estilos en
// línea a propósito: no depende de los tokens de la red ni del tema, y se ve igual en Trámites y en el hub.
export function MaintenancePage() {
  return (
    <main
      style={{
        minHeight: "100vh",
        display: "flex",
        flexDirection: "column",
        alignItems: "center",
        justifyContent: "center",
        gap: "2rem",
        padding: "2rem 1.5rem",
        background: "#162B5B",
        color: "#FFFFFF",
        textAlign: "center",
      }}
    >
      {/* eslint-disable-next-line @next/next/no-img-element */}
      <img src="/assets/logo-flit-white.svg" alt="FLIT" style={{ width: "min(420px, 75vw)", height: "auto" }} />
      <h1 style={{ margin: 0, fontSize: "clamp(1.75rem, 5vw, 3.25rem)", fontWeight: 700, lineHeight: 1.15 }}>
        Estamos en mantenimiento
      </h1>
      <p style={{ margin: 0, maxWidth: "40rem", fontSize: "clamp(1rem, 2.2vw, 1.25rem)", lineHeight: 1.6, opacity: 0.85 }}>
        Estamos realizando mejoras en la plataforma. Volveremos a estar disponibles muy pronto.
      </p>
    </main>
  );
}
