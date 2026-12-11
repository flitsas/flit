import { formatDay, formatNumber, formatPlainDay } from "../../lib/trpc";

type Ubicacion = { id: number; direccion: string; municipio: string; codigo: string | null; tecnologia: string | null; estado: string; inicio: string | null; vence: string | null };
type Props = {
  fecha: string | null; codigo: string | null; autoridad: string;
  cruce: { estado: "sin_registro" | "fuera_de_vigencia" | "infraccion_no_autorizada" | "con_ubicaciones"; total: number; vigentes: number; aplicables: number; corte: string | null; sinOperacion: boolean; ubicaciones: Ubicacion[] };
};
const plural = (n: number, uno: string, varios: string) => `${formatNumber(n)} ${n === 1 ? uno : varios}`;

/** Cruce del comparendo con el registro público de ubicaciones autorizadas para detección por cámara. */
export function Camaras({ fecha, codigo, autoridad, cruce }: Props) {
  const dia = formatPlainDay(fecha) ?? "la fecha del hecho";
  const sin = cruce.estado !== "con_ubicaciones";
  const titulo = cruce.estado === "sin_registro" ? "La autoridad no figura con ninguna ubicación autorizada"
    : cruce.estado === "fuera_de_vigencia" ? "Ninguna de sus ubicaciones tenía autorización vigente ese día"
    : cruce.estado === "infraccion_no_autorizada" ? `Ninguna ubicación vigente estaba autorizada para ${codigo ?? "esta infracción"}`
    : `${plural(cruce.aplicables, "ubicación podía", "ubicaciones podían")} detectar esta infracción ese día`;
  const texto = cruce.estado === "sin_registro" ? `No consta ninguna ubicación autorizada a nombre de la autoridad de tránsito de ${autoridad}. Es un argumento de fondo: le corresponde a la autoridad acreditar el acto de autorización.`
    : cruce.estado === "fuera_de_vigencia" ? `La autoridad tiene ${plural(cruce.total, "ubicación", "ubicaciones")}, pero ninguna con autorización vigente el ${dia}. Es un argumento de fondo.`
    : cruce.estado === "infraccion_no_autorizada" ? `El ${dia} la autoridad tenía ${plural(cruce.vigentes, "ubicación vigente", "ubicaciones vigentes")}, y ninguna incluye ${codigo ?? "esta infracción"} entre las conductas que puede detectar. Es un argumento de fondo.`
    : `El comparendo no indica en qué cámara se tomó. En el derecho de petición se le exige a la autoridad identificarla, para contrastarla con estas ubicaciones.${cruce.sinOperacion ? " Ninguna de ellas reporta inicio de operación antes de esa fecha." : ""}`;
  return (
    <section className={`panel cams${sin ? " cams--alert" : ""}`}>
      <p className="eyebrow">Autorización de la cámara</p>
      <h2>{titulo}</h2>
      <p className="panel__lead panel__lead--wide">{texto}</p>
      {cruce.ubicaciones.length > 0 && (
        <ul className="cams__list">
          {cruce.ubicaciones.map(item => (
            <li key={item.id}>
              <strong>{item.direccion || "Sin dirección registrada"}</strong>
              <span>{[item.municipio, item.tecnologia, item.estado].filter(Boolean).join(" · ")}</span>
              <small>{item.inicio ? `Opera desde el ${formatPlainDay(item.inicio)}` : "Sin inicio de operación reportado"}{item.vence ? ` · Autorizada hasta el ${formatPlainDay(item.vence)}` : ""}</small>
            </li>
          ))}
        </ul>
      )}
      {cruce.aplicables > cruce.ubicaciones.length && <p className="panel__foot">Y {formatNumber(cruce.aplicables - cruce.ubicaciones.length)} más.</p>}
      <p className="panel__foot">{cruce.corte ? `Ubicaciones autorizadas vigentes al ${formatDay(cruce.corte)}.` : "Ubicaciones autorizadas vigentes."}</p>
    </section>
  );
}
