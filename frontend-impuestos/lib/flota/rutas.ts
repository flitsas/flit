// D4: /liquidaciones/placas (vista paralela de la rama anterior) se fusionó en las pestañas TODAS y POR PLACA de
// /liquidaciones. La ruta vieja redirige a la pestaña equivalente y conserva la compañía elegida (?empresa).
export function destinoPlacasVieja(params: URLSearchParams): string {
  const destino = new URLSearchParams();
  if (params.get("origen") === "express") destino.set("tipo", "INDIVIDUAL");
  const empresa = params.get("empresa");
  if (empresa) destino.set("empresa", empresa);
  const q = destino.toString();
  return q ? `/liquidaciones?${q}` : "/liquidaciones";
}
