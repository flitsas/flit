import type { VarianteProgramar } from "@/components/reportes/resumen/ProgramarInforme";
import { diaColombia } from "@/lib/format/date";
import { borrarEnvioSeguimiento, enviarAhoraSeguimiento, guardarEnvioSeguimiento, listarEnviosSeguimiento } from "@/lib/api/envios-seguimiento";
import { fechaLarga } from "./textos";

/** El diálogo de «Programar informe», para el mensaje del día: de lunes a viernes a las 8:00 a. m., sin mensual ni PDF. */
export const PROGRAMAR_SEGUIMIENTO: VarianteProgramar = {
  titulo: "Programar por correo",
  descripcion: "El mensaje del día llega por correo a la hora que elijas. Es interno de FLIT: no lo envíes a la empresa.",
  etiquetaEmpresa: "Empresa",
  ejemplos: { para: "nombre@flitsas.com", cc: "copia@flitsas.com" },
  nombre: "el seguimiento",
  sinEmpresa: "Elige una empresa para programar el seguimiento",
  etiquetaLista: "Seguimientos programados",
  vacio: "Todavía no hay correos programados.",
  alBorrar: "Se borrará esta programación. El seguimiento dejará de llegar por correo en estos días.",
  etiquetaPeriodo: "Periodo del mensaje",
  ayudaPeriodo: "Cada correo empieza donde terminó el anterior, así ningún día queda sin cubrir. El primero cubre desde las 8:00 a. m. del día hábil anterior.",
  periodo: () => "Desde el envío anterior",
  asuntoPorDefecto: "Seguimiento de Comparendos · {{empresa}} · {{fecha}}",
  datosAsunto: (empresa) => [
    { id: "empresa", marca: "{{empresa}}", boton: "Empresa", valor: empresa },
    { id: "fecha", marca: "{{fecha}}", boton: "Fecha del envío", valor: fechaLarga(diaColombia()) },
  ],
  cuerpoPorDefecto: null,
  nota: "Llega el mismo mensaje que se copia en esta pestaña, también cuando no hay novedades.",
  conMensual: false,
  inicial: { diasSemana: [1, 2, 3, 4, 5], hora: "08:00" },
  listar: listarEnviosSeguimiento,
  guardar: guardarEnvioSeguimiento,
  borrar: borrarEnvioSeguimiento,
  enviarAhora: enviarAhoraSeguimiento,
};
