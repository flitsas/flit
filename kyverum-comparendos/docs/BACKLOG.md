# Backlog — Seguimiento de comparendos

Corte: 20/11/2026, producción con el manual del sistema y las correcciones de su recorrido QA. Se actualiza en el mismo PR de cada entrega: lo cerrado se tacha
aquí y solo queda abierto lo que no se pudo terminar o validar, con su siguiente paso. Las preguntas que antes
quedaban para el banco las decide el equipo con fuente (`docs/investigacion/pesv-y-flota.md`, sección 12).

## Impuesto vehicular

### Departamentos conectados (18 de 28 conectables)

| Departamento | Cómo se consulta | Validado con |
|---|---|---|
| Antioquia | NIT con dígito de verificación, cuestionario | GRL641, GVK664, KON223, USW897 |
| Arauca | Solo placa, navegador sin pantalla (EDESK PRISMA) | Verificado en vivo (01/12/2026) |
| Bogotá | NIT sin dígito; lee la factura pendiente | LNZ117, IVW155 |
| Bolívar | Solo placa | primera entrega |
| Boyacá | NIT sin dígito | KQR915 (18/11/2026: 2023 a 2026 al día) |
| Caquetá | Solo placa, navegador sin pantalla (EDESK PRISMA) | PSZ013 (19/11/2026: 2026 con deuda, 2025 pagado) |
| Cauca | Placa y documento, SIVER directo (`softwareenlanube.net`) | Verificado en vivo sin proxy (01/12/2026) |
| Cesar | NIT sin dígito | GCU146 |
| Córdoba | Solo placa | IUS547 |
| Cundinamarca | NIT sin dígito | KFZ871 y otras |
| Guaviare | Placa y documento, SIVER directo (`sivervguaviare.aplicativosenlinea.com`) | Verificado en vivo sin proxy (01/12/2026) |
| Huila | Solo placa, navegador sin pantalla (EDESK PRISMA) | FWV439 (01/12/2026: 2023-2026 proceso jurídico, 2019-2022 pagado) |
| La Guajira | Solo placa, navegador sin pantalla (EDESK PRISMA) | Verificado en vivo (01/12/2026) |
| Norte de Santander | Solo placa | PQR744, PQR646 |
| Putumayo | Solo placa, navegador sin pantalla (EDESK PRISMA) | Verificado en vivo (01/12/2026) |
| Santander | Solo placa, navegador sin pantalla (EDESK PRISMA) | PUS342 (19/11/2026: 2025 y 2026 pagados) |
| Tolima | NIT sin dígito, salida colombiana (SIVER, versión propia) | GWP353, FQO974 al día; KRP339 y NYZ610 con 2026 en mora y sanción (19/11/2026) |
| Valle del Cauca | NIT sin dígito, cuestionario | LQM344, OYN616, DSL301 |

Regla aprendida: cada portal reconoce el NIT de una forma distinta (con o sin dígito de verificación). Se prueban
las dos antes de concluir que el portal no tiene el vehículo.

### Cerrado el 13/11/2026

- [x] Historial completo por vigencia (fecha de pago, valor, avalúo, formulario) — PR 83
- [x] Sin lenguaje interno en pantalla ni en mensajes — PR 83 y 84
- [x] Antioquia — PR 85
- [x] Verificación nocturna: se detiene a tiempo, reparte entre empresas, dos ventanas — PR 86
- [x] Servicio de consultas: con NIT solo se consulta el tipo NIT (kyverum-runt PR 91)
- [x] Una acción en una fila ya no bloquea las demás filas (11 pantallas) — PR 87
- [x] Norte de Santander — PR 88
- [x] Valle del Cauca — PR 89
- [x] Cesar — PR 90
- [x] Bogotá en mora con valor, fecha límite, avalúo y factura — PR 91
- [x] Córdoba — PR 92
- [x] Botón de tema claro u oscuro a la vista — PR 93
- [x] Placa con datos que vuelve vacía se reintenta — PR 94

### Cerrado el 19/11/2026

- [x] Tolima (4 particulares) con consulta automática: el mismo SIVER de Cundinamarca en otra versión (el formulario
  redirige al listado, que no separa la deuda por secciones). Dos de las cuatro placas deben 2026 con mora y sanción
  ($13.997.000 y $22.545.000) — PR de la rama `feat/impuesto-tolima`
- [x] Santander (31 particulares) y Caquetá (3) con consulta automática: EDESK PRISMA de SYC, consulta pública por placa
  sin captcha y sin cuenta, recorrida con el navegador sin pantalla del servidor — PR de la rama `feat/impuesto-prisma`

### Cerrado el 18/11/2026

- [x] Cambio de infractor: la carta generada queda guardada (cifrada) y unida al trámite al registrar o radicar la
  solicitud, en cualquier orden; se abre de nuevo con «Ver carta» y el diálogo ofrece el siguiente paso — PR de la
  rama `fix/carta-cambio-infractor`

- [x] Cambio de infractor automático: la empresa guarda su cuenta de la sede (cifrada) y el sistema entra solo,
  prepara cada mañana el lote de comparendos con descuento que tienen conductor, una persona lo confirma con un clic
  y el sistema radica y trae los estados. Conductor por placa desde el archivo del banco o escrito a mano (cifrado)

### Abierto: lo puede hacer el equipo

| Pendiente | Estado | Qué falta |
|---|---|---|
| Casanare | Portal en actualización por la Gobernación (verificado 01/12/2026) | En `impuestos.casanare.gov.co/impuesto-vehiculos`, el botón `Liquidar` está deshabilitado con aviso de actualización del sistema y `/vehiculo/paz-y-salvo/consulta` exige inicio de sesión. Reconectar cuando la Gobernación reactive la liquidación pública. |

### Decidido por el equipo: van por archivo o consulta asistida (19/11/2026)

| Departamento | Qué se sabe | Decisión |
|---|---|---|
| Quindío (6 particulares), Risaralda (13), Caldas (11), Nariño (2) | Los cuatro validan con Cloudflare Turnstile en el servidor. Nariño cambió desde la investigación del 13/11: ya no es «sin barreras», ahora usa Turnstile y prueba de trabajo, igual que Caldas y Quindío (operador Datasoft). Se verificó el 19/11 con LTX372: la prueba de trabajo pasa, pero la consulta rechaza el token del servicio de resolución. Quindío y Risaralda mostraron lo mismo antes; Caldas tiene el mismo mecanismo que Nariño y no se probó en vivo. | No se automatiza más allá: hacerlo exigiría un navegador que se haga pasar por una persona para engañar la detección de bots del portal. Una persona de la empresa consulta en el portal y carga el estado de cuenta por archivo; la plataforma no marca esos vehículos al día mientras tanto. |
| Sucre (7 particulares) | Captcha de imagen en cada consulta. | La misma decisión. |

### Abierto: requiere una acción en los portales a nombre de la empresa

| Pendiente | Siguiente paso |
|---|---|
| Atlántico (46 particulares) | Revisado el 19/11/2026. Hay consulta pública de la liquidación (placa, NIT, marca y modelo), pero el botón Consultar genera antes un token de reCAPTCHA Enterprise, y el ingreso con cuenta usa el mismo mecanismo: no se automatiza sin resolver captcha. El registro («Regístrate») no abrió en el navegador de prueba. Camino: cuenta de la empresa con ingreso asistido, como la sede del RUNT (una persona entra, la plataforma usa la sesión). Falta que el PO indique el correo de la empresa que recibe el código y la persona que registra. Mientras tanto, estado de cuenta por archivo. |
| Meta (7), Magdalena (1) | Crear una cuenta de la empresa en cada portal. La plataforma llena el registro con aprobación del PO; la contraseña y el código de verificación los pone una persona. |
| Vehículos «a nombre de otro propietario» (858 por conciliar el 19/11/2026) | Ya no es una lista para el banco: están en la cola de conciliación de Activos, donde cada uno se marca vendido, traspasado, de baja o por aclarar, con fecha. El indicador «Activos sin control» mide el avance. |
| Valor de las vigencias en mora de Antioquia | El portal solo da el valor al liquidar, y liquidar presenta una declaración a nombre de la empresa. La plataforma no liquida sola; una persona de la empresa lo hace desde el portal y el resultado se carga por archivo. |

### Sin consulta en línea

Chocó, Amazonas, Vaupés, Vichada y San Andrés: el estado de cuenta se carga por archivo.

## Flota

| Indicador (19/11/2026) | Valor |
|---|---|
| Vehículos | 4.754 |
| Con departamento de matrícula | 3.643 |
| A nombre de otro propietario (cola de conciliación) | 1.107 |
| Particulares con departamento | 2.642; 2.509 en departamentos con conector |
| Vehículos con impuesto consultado | 1.303 (3.233 vigencias, 26 placas con deuda); 28 sin registro en el portal, 8 con error que se reintentan |
| Particulares con conector que faltan por consultar | 1.170; el lote nocturno hace 300 por noche, al día hacia el 23/11/2026 |

La verificación corre cada noche a las 19:00 y a la 1:00; la consulta de impuestos, a las 3:30.

## Control del activo (en producción desde el 18/11/2026, f642746)

- Riesgo por vehículo, cumplimiento por contrato, siniestros, mantenimiento, odómetro y conciliación del inventario
  (migración 0039). Primer corte en producción: 975 vehículos en riesgo alto, 3.094 en medio, 857 por conciliar.
- [x] Módulo PESV (46af0e7, 18/11/2026): 24 pasos por nivel, plan anual, metas, indicadores de la Tabla 10, hallazgos,
  infracciones por código (literal k) y reporte anual en PDF.
- [x] Carpeta PESV del vehículo en el portal del locatario (00d0eb4, 19/11/2026): documentos, impuesto, siniestros,
  mantenimiento, kilometraje e infracciones por código del año, solo de lo ocurrido bajo el contrato, con PDF.
- [x] Indicadores del mes para la gerencia en Activos (00d0eb4 y f2952af, 19/11/2026): exposición por comparendos,
  recobro, siniestralidad, documentos vencidos, activos sin control y contratos con causal. Cada uno filtra lo que
  cuenta; sin contratos cargados, recobro y causal lo dicen y llevan a cargarlos. Primer corte en producción: 96,3 %
  de exposición, 106 vehículos con documentos vencidos, 858 sin control.
  Recorrido del 19/11 (403eadf, #112): al tocar un indicador la página bajaba de más y la barra de vistas tapaba
  el buscador de la lista en pantallas de más de 900 px; corregido y verificado a 1440, 1000, 900, 800 y 390 px.
- [x] Preguntas abiertas del PESV y la flota decididas por el equipo con fuente (sección 12 de la investigación).
- Datos por cargar en la plataforma (cada uno tiene su plantilla en Activos o Recobro):
  - Contratos (Recobro): hoy hay 0 en producción. Sin ellos no hay cumplimiento por contrato, recobro, enlace del
    locatario ni carpeta PESV.
  - Siniestros de la aseguradora y mantenimientos del taller o de Renting Colombia (Activos): formato propio, archivo
    mensual; la carga descarta nombres y documentos de personas.
  - Datos del activo: fecha de entrega y valor (Activos). Marca, línea y VIN ya no: desde el 19/11/2026 la verificación
    semanal los toma del registro de tránsito cuando están vacíos (lo que la empresa cargue a mano se respeta); toda la
    flota los tendrá en unos 7 días.
  - PESV propio del banco: vehículos, conductores, colaboradores y cargo del líder (PESV, «Datos del PESV»). Mientras
    no se registren, el nivel se calcula con la flota y la pantalla avisa que los vehículos en leasing son del PESV del
    locatario.

## Manual del sistema (20/11/2026)

- [x] Manual con diseño FLIT y 44 capturas de pruebas en vivo, en la plataforma («Manual del sistema» en el menú de la
  cuenta, solo con sesión). Capítulo nuevo del PESV. Recorrido de dos agentes QA por todo el manual: 9 defectos P2 y 27
  P3; los de la plataforma corregidos en el mismo PR (peticiones vencidas tras insistir, «Pagados» en Pagos, pago en
  Flota, impuesto sin servicio conocido, odómetro desde mantenimientos, pasos de recobro en el servidor, textos y
  accesibilidad) y el resto ajustado en el texto.
- Por validar en vivo cuando haya con qué: radicar en la sede con la cuenta real de la empresa; la casilla del resumen
  diario y «Enviarme una prueba» (el correo está apagado en el ambiente de prueba); «Probar» una dirección de avisos
  con un sistema real de la empresa.

## Otros pendientes heredados

- [x] Autorización del banco para guardar datos de tenedores y conductores (Ley 1581): confirmada por el PO el
  18/11/2026. Los datos se guardan cifrados y cada uso queda en auditoría.
- Avisos al banco y a las gobernaciones sobre credenciales expuestas en portales públicos (no se usaron).
