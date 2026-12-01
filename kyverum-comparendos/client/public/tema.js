// Aplica el tema antes de pintar: el elegido en este equipo o, si no hay, el del sistema.
(function () {
  var elegido = null;
  try { elegido = localStorage.getItem("tema"); } catch (error) { elegido = null; }
  var oscuro = elegido === "oscuro" || (elegido !== "claro" && window.matchMedia("(prefers-color-scheme: dark)").matches);
  document.documentElement.setAttribute("data-theme", oscuro ? "dark" : "light");
})();
