/**
 * Interruptores y canales de DR. FLIT que se hornean en el build de cada app (`NEXT_PUBLIC_*`). Módulo
 * pequeño a propósito: lo importan la entrada siempre cargada y pantallas fuera del chat (Ayuda).
 */
function envOrNull(value: string | undefined): string | null {
  const v = value?.trim();
  return v ? v : null;
}

/**
 * HU-F — canales de soporte configurables por ambiente (`NEXT_PUBLIC_DR_FLIT_SUPPORT_*`). El teléfono NO
 * tiene respaldo: sin configurar no se muestra, antes que mostrar un número inventado. El correo conserva
 * el respaldo institucional. Bug #14629: el único canal de radicación es el caso dentro del chat.
 */
export const DR_FLIT_SUPPORT_EMAIL = envOrNull(process.env.NEXT_PUBLIC_DR_FLIT_SUPPORT_EMAIL) ?? "soporte@flitsas.com";
export const DR_FLIT_SUPPORT_PHONE: string | null = envOrNull(process.env.NEXT_PUBLIC_DR_FLIT_SUPPORT_PHONE);

/**
 * Épica #12718 — apagado rápido del chat con LLM (`NEXT_PUBLIC_DR_FLIT_CHAT_ENABLED`). Encendido por
 * defecto; con `false` el texto libre vuelve a pedir que se elija una opción del menú.
 */
export const DR_FLIT_CHAT_ENABLED = process.env.NEXT_PUBLIC_DR_FLIT_CHAT_ENABLED?.trim() !== "false";

/**
 * HU #14770 — `NEXT_PUBLIC_DR_FLIT_UI_ENABLED=true` fuerza la UI encendida (local o emergencia). Sin ella
 * manda el interruptor por producto del servidor (`useDrFlitVisibility`).
 */
export const DR_FLIT_UI_ENABLED = process.env.NEXT_PUBLIC_DR_FLIT_UI_ENABLED?.trim() === "true";
