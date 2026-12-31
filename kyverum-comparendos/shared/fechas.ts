/** Un día AAAA-MM-DD que existe en el calendario y cae dentro del rango que tiene sentido para el dato. */
export function esDiaReal(value: unknown, min = "2000-01-01", max = "2100-12-31"): value is string {
  if (typeof value !== "string" || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const t = Date.parse(`${value}T00:00:00Z`);
  return !Number.isNaN(t) && new Date(t).toISOString().slice(0, 10) === value && value >= min && value <= max;
}
