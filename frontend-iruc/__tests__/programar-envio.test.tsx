import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ConsultaPersonalizada } from "@/components/reportes/ConsultaPersonalizada";
import { ApiError } from "@/lib/api";
import type { ConsultaGuardada } from "@/lib/reportes/consulta-personalizada";
import type { GuardarProgramacion, MensajeEnvio, Programacion, ResultadoEnvio } from "@/lib/reportes/programacion";

// Correos ficticios en el dominio reservado `example.com`.
const PARA = "destino@example.com";
const COPIA = "copia@example.com";
const SUGERIDO = { asunto: "Reporte IRUC: {{consulta}}", cuerpo: "Hola,\n\n{{tabla}}" };

const SISTEMA: ConsultaGuardada = {
  id: "sistema-fallidas",
  nombre: "Fallidas",
  tipo: "Sistema",
  soloLectura: true,
  filtros: { periodo: "todo" },
  campos: ["fecha"],
};
const PROPIA: ConsultaGuardada = {
  id: "p1",
  nombre: "Mis placas",
  tipo: "Propia",
  soloLectura: false,
  filtros: { periodo: "30dias" },
  campos: ["fecha", "placa"],
};

function programada(datos: Partial<Programacion> = {}): Programacion {
  return {
    consultaId: "p1",
    periodicidad: "mensual",
    diasSemana: [],
    diaMes: 15,
    hora: "08:00",
    para: [PARA],
    cc: [],
    asunto: "Mi asunto",
    cuerpo: "Mi cuerpo",
    activa: true,
    proximaEjecucion: "2027-01-15T13:00:00+00:00",
    ultimoEnvio: null,
    todasLasCompanias: false,
    tenantId: "t1",
    ...datos,
  };
}

function enviosDe(actual: Programacion | null = null) {
  return {
    obtener: vi.fn(async () => actual),
    guardar: vi.fn(async (id: string, datos: GuardarProgramacion) => programada({ ...datos, consultaId: id })),
    textoSugerido: vi.fn(async () => SUGERIDO),
    pausar: vi.fn(async () => programada({ activa: false, proximaEjecucion: null })),
    reanudar: vi.fn(async () => programada()),
    enviarAhora: vi.fn(async (_id: string, m: MensajeEnvio): Promise<ResultadoEnvio> => ({
      enviado: true,
      mensaje: `El correo salió a ${m.para.join(", ")}.${m.cc.length ? ` Copia a ${m.cc.join(", ")}.` : ""}`,
      para: m.para,
      cc: m.cc,
    })),
  };
}

async function montar(envios = enviosDe(), superAdmin = false) {
  render(
    <ConsultaPersonalizada
      superAdmin={superAdmin}
      envios={envios}
      repo={{ ejecutar: async () => ({ total: 0, pagina: 1, tamano: 10, filas: [] }) }}
      catalogo={{ servicios: async () => [] }}
      empresas={{ clientes: async () => [] }}
      guardadas={{ listar: async () => [SISTEMA, PROPIA], crear: vi.fn(), actualizar: vi.fn(), borrar: vi.fn() }}
    />,
  );
  await screen.findByText("0 consultas");
  return envios;
}

function elegirConsulta(tipo: "Sistema" | "Propia", nombre: RegExp) {
  fireEvent.click(screen.getByRole("radio", { name: tipo }));
  fireEvent.focus(screen.getByRole("combobox", { name: "Consulta" }));
  fireEvent.click(screen.getByRole("combobox", { name: "Consulta" }));
  const opcion = screen.getByRole("option", { name: nombre });
  fireEvent.mouseDown(opcion);
  if (opcion.isConnected) fireEvent.click(opcion);
}

const menu = () => fireEvent.click(screen.getByRole("button", { name: /^Acciones de la consulta/ }));
const modal = () => screen.getByRole("dialog", { name: "Programar envío" });
const en = () => within(modal());

async function abrir(envios = enviosDe(), superAdmin = false) {
  await montar(envios, superAdmin);
  elegirConsulta("Propia", /Mis placas/);
  fireEvent.click(screen.getByRole("button", { name: "Programar envío" }));
  await waitFor(() => expect(en().getByRole("button", { name: "Guardar envío" })).toBeEnabled());
  return envios;
}

const escribir = (etiqueta: string, valor: string) => fireEvent.change(en().getByLabelText(etiqueta), { target: { value: valor } });
function agregarCorreo(etiqueta: string, correo: string) {
  escribir(etiqueta, correo);
  fireEvent.keyDown(en().getByLabelText(etiqueta), { key: "Enter" });
}
const guardar = () => fireEvent.click(en().getByRole("button", { name: "Guardar envío" }));

describe("Programar envío (HU #15175)", () => {
  it("Abrir: botón junto a «Guardar consulta» (una sola vez), con periodicidad, días, hora, Para, CC, asunto y cuerpo", async () => {
    await montar();
    elegirConsulta("Propia", /Mis placas/);
    menu();
    expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["Renombrar", "Borrar"]);
    fireEvent.click(screen.getByRole("button", { name: "Programar envío" }));
    expect(await en().findByText("Esta consulta todavía no se envía por correo.")).toBeInTheDocument();
    expect(en().getByRole("radiogroup", { name: "Periodicidad" })).toBeInTheDocument();
    expect(en().getByRole("checkbox", { name: "Lunes" })).toBeInTheDocument();
    for (const campo of ["Hora (Colombia)", "Para", "CC (opcional)", "Asunto", "Cuerpo del correo"]) expect(en().getByLabelText(campo)).toBeInTheDocument();
    expect(within(en().getByLabelText("Hora (Colombia)")).getAllByRole("option")).toHaveLength(24);
    expect(en().getByText(/aparecen en «Para», visibles para todos/)).toBeInTheDocument();
    expect(en().getByText(/datos personales: solo se usan para este envío/)).toBeInTheDocument();
    expect(en().getByText(/como está guardada/)).toBeInTheDocument();
    expect(en().queryByText(/hay que borrar la consulta/)).not.toBeInTheDocument();
    expect(en().queryByText(/Puedes usar/)).not.toBeInTheDocument();
  });

  it("Semanal sin día: «Elige al menos un día.» y no guarda", async () => {
    const envios = await abrir();
    agregarCorreo("Para", PARA);
    escribir("Asunto", "Mi asunto");
    guardar();
    expect(en().getByRole("alert")).toHaveTextContent("Elige al menos un día.");
    expect(envios.guardar).not.toHaveBeenCalled();
  });

  it("Sin Para: «Escribe al menos un Para.»", async () => {
    const envios = await abrir();
    fireEvent.click(en().getByRole("checkbox", { name: "Lunes" }));
    escribir("Asunto", "Mi asunto");
    guardar();
    expect(en().getByRole("alert")).toHaveTextContent("Escribe al menos un Para.");
    expect(envios.guardar).not.toHaveBeenCalled();
  });

  it("Mensual, día 15, 08:00: informa el día y la hora, con la copia", async () => {
    const envios = await abrir();
    fireEvent.click(en().getByRole("radio", { name: "Mensual" }));
    fireEvent.change(en().getByLabelText("Día del mes"), { target: { value: "15" } });
    agregarCorreo("Para", PARA);
    // Lo escrito sin agregar también se envía.
    escribir("CC (opcional)", COPIA);
    escribir("Asunto", "Mi asunto");
    guardar();
    expect(
      await screen.findByText(`Envío programado: el día 15 de cada mes a las 08:00 (hora de Colombia). Con copia a ${COPIA} (aparece en «Para»).`),
    ).toBeInTheDocument();
    expect(envios.guardar).toHaveBeenCalledWith("p1", {
      periodicidad: "mensual",
      diasSemana: [],
      diaMes: 15,
      hora: "08:00",
      para: [PARA],
      cc: [COPIA],
      asunto: "Mi asunto",
      cuerpo: "",
    });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("Texto sugerido: reemplaza asunto y cuerpo y lo informa", async () => {
    await abrir();
    escribir("Asunto", "Lo mío");
    escribir("Cuerpo del correo", "Mi texto");
    fireEvent.click(en().getByRole("button", { name: "Texto sugerido" }));
    expect(await en().findByText("El texto sugerido reemplazó el asunto y el cuerpo.")).toBeInTheDocument();
    expect(en().getByLabelText("Asunto")).toHaveValue(SUGERIDO.asunto);
    expect(en().getByLabelText("Cuerpo del correo")).toHaveValue(SUGERIDO.cuerpo);
  });

  it("Cargando: el botón queda en espera y se ve el cargador de FLIT", async () => {
    const envios = enviosDe();
    envios.guardar.mockImplementationOnce(() => new Promise<Programacion>(() => undefined));
    await abrir(envios);
    fireEvent.click(en().getByRole("checkbox", { name: "Lunes" }));
    agregarCorreo("Para", PARA);
    escribir("Asunto", "Mi asunto");
    guardar();
    expect(en().getByRole("button", { name: "Guardar envío" })).toHaveAttribute("aria-busy", "true");
    expect(en().getByRole("status", { name: "Guardando…" })).toBeInTheDocument();
    guardar();
    expect(envios.guardar).toHaveBeenCalledTimes(1);
  });

  it("con programación guardada: la carga en el formulario y dice cuándo sale", async () => {
    await abrir(enviosDe(programada()));
    expect(en().getByText("Se envía el día 15 de cada mes a las 08:00 (hora de Colombia). Próximo envío: 15/01/2027 08:00.")).toBeInTheDocument();
    expect(en().getByLabelText("Asunto")).toHaveValue("Mi asunto");
    expect(en().getByRole("button", { name: `Quitar ${PARA}` })).toBeInTheDocument();
  });

  it("si no carga la programación, ofrece reintentar y no deja guardar", async () => {
    const envios = enviosDe();
    envios.obtener.mockRejectedValueOnce(new Error("x"));
    await montar(envios);
    elegirConsulta("Propia", /Mis placas/);
    fireEvent.click(screen.getByRole("button", { name: "Programar envío" }));
    expect(await en().findByText("No se pudo cargar la programación de esta consulta.")).toBeInTheDocument();
    expect(en().getByRole("button", { name: "Guardar envío" })).toBeDisabled();
    fireEvent.click(en().getByRole("button", { name: "Reintentar" }));
    expect(await en().findByLabelText("Asunto")).toBeInTheDocument();
  });

  it("muestra junto al campo el mensaje del servidor", async () => {
    const envios = enviosDe(programada());
    envios.guardar.mockRejectedValueOnce(new ApiError(400, "x", undefined, { cuerpo: ["Variable desconocida: {{otra}}."] }));
    await abrir(envios);
    guardar();
    expect(await en().findByText("Variable desconocida: {{otra}}.")).toBeInTheDocument();
    expect(en().getByLabelText("Cuerpo del correo")).toHaveAttribute("aria-invalid", "true");
  });

  it("fichas: rechaza lo que no es correo, admite pegar una lista y no pasa de 10", async () => {
    const envios = await abrir(enviosDe(programada()));
    agregarCorreo("Para", "no-es-correo");
    expect(en().getByRole("alert")).toHaveTextContent("Correo no válido: no-es-correo.");
    const lista = Array.from({ length: 10 }, (_, i) => `p${i}@example.com`).join("; ");
    escribir("Para", "");
    fireEvent.paste(en().getByLabelText("Para"), { clipboardData: { getData: () => lista } });
    expect(en().getAllByRole("button", { name: /^Quitar / })).toHaveLength(11);
    guardar();
    expect(en().getByRole("alert")).toHaveTextContent("Máximo 10 correos entre Para y CC.");
    expect(envios.guardar).not.toHaveBeenCalled();
  });

  it("Super Admin: dice de qué compañías son los datos", async () => {
    await abrir(enviosDe(), true);
    expect(en().getByText(/El correo lleva datos de todas las compañías\./)).toBeInTheDocument();
  });
});

describe("Pausar y reanudar el envío", () => {
  const PAUSADA = "Envío en pausa. No saldrá ningún correo hasta que lo reanudes. Al reanudarlo se enviará el día 15 de cada mes a las 08:00 (hora de Colombia).";
  const pulsar = (nombre: string) => fireEvent.click(en().getByRole("button", { name: nombre }));
  const sinPausa = () => expect(en().queryByRole("button", { name: /^(Pausar|Reanudar) envío$/ })).not.toBeInTheDocument();

  it("sin programación no aparece nada de pausa", async () => {
    await abrir();
    sinPausa();
    expect(en().queryByText(/pausa/i)).not.toBeInTheDocument();
  });

  it("pausar: cambia la frase y el botón primario, avisa y conserva lo escrito", async () => {
    const envios = await abrir(enviosDe(programada()));
    escribir("Asunto", "Sin guardar");
    pulsar("Pausar envío");
    expect(await screen.findByText("Envío pausado.")).toBeInTheDocument();
    expect(envios.pausar).toHaveBeenCalledWith("p1");
    expect(en().getByText(PAUSADA)).toBeInTheDocument();
    expect(en().queryByText(/Próximo envío/)).not.toBeInTheDocument();
    expect(en().getByRole("button", { name: "Reanudar envío" })).toBeInTheDocument();
    expect(en().getByRole("button", { name: "Guardar y reanudar" })).toBeEnabled();
    expect(en().getByRole("button", { name: "Enviar ahora" })).toBeEnabled();
    expect(en().getByLabelText("Asunto")).toHaveValue("Sin guardar");
  });

  it("reanudar: vuelve el próximo envío y avisa", async () => {
    const envios = await abrir(enviosDe(programada()));
    pulsar("Pausar envío");
    fireEvent.click(await en().findByRole("button", { name: "Reanudar envío" }));
    expect(await screen.findByText("Envío reanudado.")).toBeInTheDocument();
    expect(envios.reanudar).toHaveBeenCalledWith("p1");
    expect(en().getByText(/Próximo envío: 15\/01\/2027 08:00\./)).toBeInTheDocument();
    expect(en().getByRole("button", { name: "Guardar envío" })).toBeEnabled();
  });

  it("abre una programación ya pausada y «Guardar y reanudar» guarda", async () => {
    const envios = enviosDe(programada({ activa: false, proximaEjecucion: null }));
    await montar(envios);
    elegirConsulta("Propia", /Mis placas/);
    fireEvent.click(screen.getByRole("button", { name: "Programar envío" }));
    expect(await en().findByText(PAUSADA)).toBeInTheDocument();
    pulsar("Guardar y reanudar");
    await waitFor(() => expect(envios.guardar).toHaveBeenCalledTimes(1));
  });

  it("si falla, lo dice sin cerrar el modal ni cambiar el estado", async () => {
    const envios = enviosDe(programada());
    envios.pausar.mockRejectedValueOnce(new Error("x"));
    await abrir(envios);
    pulsar("Pausar envío");
    expect(await en().findByText("No se pudo pausar el envío. Intenta de nuevo.")).toBeInTheDocument();
    expect(en().getByRole("button", { name: "Pausar envío" })).toBeInTheDocument();
  });

  it("mientras pausa: cargador de FLIT, sin repetir ni guardar", async () => {
    const envios = enviosDe(programada());
    envios.pausar.mockImplementationOnce(() => new Promise<Programacion>(() => undefined));
    await abrir(envios);
    pulsar("Pausar envío");
    pulsar("Pausar envío");
    expect(envios.pausar).toHaveBeenCalledTimes(1);
    expect(en().getByRole("status", { name: "Pausando…" })).toBeInTheDocument();
    expect(en().getByRole("button", { name: "Guardar envío" })).toBeDisabled();
  });
});

describe("Insertar en el mensaje y «Así se verá»", () => {
  const insertar = (nombre: string) => fireEvent.click(en().getByRole("button", { name: `Insertar ${nombre}` }));
  const cuadro = (etiqueta: string) => en().getByLabelText(etiqueta) as HTMLInputElement;
  const previa = () => en().getByTestId("vista-previa");

  it("inserta en el cursor del cuerpo y devuelve el foco", async () => {
    await abrir();
    escribir("Cuerpo del correo", "Hola  fin");
    fireEvent.focus(cuadro("Cuerpo del correo"));
    cuadro("Cuerpo del correo").setSelectionRange(5, 5);
    insertar("total de filas");
    expect(cuadro("Cuerpo del correo")).toHaveValue("Hola {{total}} fin");
    expect(cuadro("Cuerpo del correo")).toHaveFocus();
    expect(cuadro("Cuerpo del correo").selectionStart).toBe(14);
  });

  it("va al asunto si fue el último enfocado; la tabla siempre al cuerpo", async () => {
    await abrir();
    escribir("Asunto", "Reporte ");
    escribir("Cuerpo del correo", "Hola ");
    fireEvent.focus(cuadro("Asunto"));
    insertar("fecha");
    expect(cuadro("Asunto")).toHaveValue("Reporte {{fecha}}");
    expect(cuadro("Asunto")).toHaveFocus();
    insertar("tabla de resultados");
    expect(cuadro("Asunto")).toHaveValue("Reporte {{fecha}}");
    expect(cuadro("Cuerpo del correo")).toHaveValue("Hola {{tabla}}");
  });

  it("vista previa en vivo con ejemplos y la tabla al final si no se inserta", async () => {
    await abrir();
    escribir("Asunto", "Reporte {{consulta}}");
    escribir("Cuerpo del correo", "Corte {{fecha}}: {{total}}. <b>x</b>");
    expect(previa()).toHaveTextContent("Asunto: Reporte Mis placas");
    expect(previa().textContent).toMatch(/Corte \d{2}\/\d{2}\/\d{4}: \[Total de filas\]\. <b>x<\/b>\s*\[Tabla de resultados\]$/);
    expect(previa().querySelector("b")).toBeNull();
  });

  it("guarda las variables tal cual", async () => {
    const envios = await abrir(enviosDe(programada({ cuerpo: "" })));
    insertar("nombre de la consulta");
    guardar();
    await waitFor(() => expect(envios.guardar).toHaveBeenCalledWith("p1", expect.objectContaining({ cuerpo: "{{consulta}}" })));
  });
});

describe("«Enviar ahora» y consulta del sistema (HU #15176)", () => {
  const enviarAhora = () => fireEvent.click(en().getByRole("button", { name: "Enviar ahora" }));
  const confirmacion = () => within(screen.getByRole("dialog", { name: "Enviar ahora" }));
  const confirmar = () => fireEvent.click(confirmacion().getByRole("button", { name: "Sí, enviar ahora" }));

  it("Enviar con filas: pide confirmación e informa a quién salió y a quién va la copia, sin guardar", async () => {
    const envios = await abrir(enviosDe(programada({ cc: [COPIA] })));
    enviarAhora();
    expect(confirmacion().getByText(PARA)).toBeInTheDocument();
    expect(envios.enviarAhora).not.toHaveBeenCalled();
    confirmar();
    expect(await en().findByText(`El correo salió a ${PARA}. Copia a ${COPIA}. La copia aparece en «Para».`)).toBeInTheDocument();
    expect(envios.enviarAhora).toHaveBeenCalledWith("p1", { para: [PARA], cc: [COPIA], asunto: "Mi asunto", cuerpo: "Mi cuerpo" });
    expect(envios.guardar).not.toHaveBeenCalled();
    expect(screen.queryByRole("dialog", { name: "Enviar ahora" })).not.toBeInTheDocument();
  });

  it("«No enviar» no manda nada", async () => {
    const envios = await abrir(enviosDe(programada()));
    enviarAhora();
    fireEvent.click(confirmacion().getByRole("button", { name: "No enviar" }));
    expect(envios.enviarAhora).not.toHaveBeenCalled();
  });

  it("Sin filas: «No hay filas. El correo no sale.»", async () => {
    const envios = enviosDe(programada());
    envios.enviarAhora.mockResolvedValueOnce({ enviado: false, mensaje: "No hay filas. El correo no sale.", para: [], cc: [] });
    await abrir(envios);
    enviarAhora();
    confirmar();
    expect(await en().findByText("No hay filas. El correo no sale.")).toBeInTheDocument();
  });

  it("Sin Para: «Escribe al menos un Para.», sin confirmar ni enviar; no exige días", async () => {
    const envios = await abrir();
    escribir("Asunto", "Mi asunto");
    enviarAhora();
    expect(en().getByRole("alert")).toHaveTextContent("Escribe al menos un Para.");
    expect(screen.queryByRole("dialog", { name: "Enviar ahora" })).not.toBeInTheDocument();
    expect(envios.enviarAhora).not.toHaveBeenCalled();
  });

  it("sexto envío en un minuto (429): lo dice en lenguaje claro", async () => {
    const envios = enviosDe(programada());
    envios.enviarAhora.mockRejectedValueOnce(new ApiError(429, "Error 429"));
    await abrir(envios);
    enviarAhora();
    confirmar();
    expect(await en().findByText("Has hecho demasiados envíos en un minuto. Espera un momento e intenta de nuevo.")).toBeInTheDocument();
  });

  it("Cargando: botón en espera y cargador de FLIT, sin enviar dos veces", async () => {
    const envios = enviosDe(programada());
    envios.enviarAhora.mockImplementationOnce(() => new Promise<ResultadoEnvio>(() => undefined));
    await abrir(envios);
    enviarAhora();
    confirmar();
    expect(confirmacion().getByRole("button", { name: "Sí, enviar ahora" })).toHaveAttribute("aria-busy", "true");
    expect(confirmacion().getByRole("status", { name: "Enviando…" })).toBeInTheDocument();
    confirmar();
    expect(envios.enviarAhora).toHaveBeenCalledTimes(1);
  });

  it("Consulta del sistema: sin calendario, explica y ofrece guardarla como propia", async () => {
    await montar();
    elegirConsulta("Sistema", /Fallidas/);
    expect(screen.queryByRole("button", { name: "Programar envío" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Acciones de la consulta/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Guardar consulta" })).not.toBeInTheDocument();
    expect(screen.getByText("Para programar el envío, primero guárdala como propia.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Guardar como propia" }));
    expect(screen.getByRole("dialog", { name: "Guardar como propia" })).toBeInTheDocument();
  });
});
