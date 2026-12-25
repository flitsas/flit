# Manuales de Seguimiento de comparendos

Plataforma: https://comparendos.kyverum.com

Versión de los manuales: 20/11/2026. Se recorrieron paso a paso en vivo ese día: dos agentes QA siguieron cada paso a
paso con las cuentas de usuario, administrador y superusuario sobre una copia local de los datos, haciendo de verdad
las acciones que escriben, y lo que no coincidía o fallaba se corrigió en la plataforma o en el texto antes de publicar.

El manual con diseño (PDF con portada, índice, un capítulo por módulo y 44 capturas de las pruebas) se descarga en la
plataforma desde el menú de la cuenta, «Manual del sistema», solo con sesión iniciada.

## Índice

| Manual | Para quién | Qué cubre |
|---|---|---|
| [Manual de usuario](usuario.md) | Personal administrativo, jurídico y de flota de cada empresa | Cada pantalla de trabajo: Tablero, Comparendos, Flota y ficha del comparendo, Conductores, Impuesto vehicular, Pagos, Puntos de fotodetección, Estadísticas, Derechos de petición, Cambio de infractor, Recobro, Aprobaciones, Secretarías, Plantilla de documentos, Fundamento legal, Control del activo y PESV |
| [Manual de administración](administracion.md) | Administradores de cada empresa y superusuarios de la plataforma | Cuentas y roles, Usuarios, contraseña temporal y cambio de clave, Integraciones, Empresas, resumen diario por correo y registro de auditoría |
| [Manual de operación](operacion.md) | Responsables de la operación y del soporte | Tareas automáticas y sus horarios, qué hacer si un dato no llega, copias de seguridad y a quién escalar |

## Público

- Personas que usan la plataforma todos los días para vigilar los comparendos de la flota, preparar y enviar
  derechos de petición, registrar pagos y controlar el recobro a clientes.
- Administradores que crean cuentas y deciden qué se aprueba antes de enviarse.
- Responsables de la operación que deben saber cuándo se actualiza cada dato y qué hacer si no llega.

No hace falta conocimiento técnico para el manual de usuario. El de administración tiene una sección de
integraciones pensada para el área de sistemas de la empresa.

## Convenciones

- Los nombres de botones, pestañas y opciones van entre comillas latinas, tal como aparecen en pantalla: «Generar
  todos», «Registrar envío».
- Los pasos van numerados en el orden en que se hacen.
- Las fechas se escriben en formato colombiano: día, mes y año (18/11/2026). Las horas son de Colombia.
- Los valores se expresan en pesos colombianos, con punto para los miles ($ 633.200). En los resúmenes la
  plataforma abrevia: «$ 3,9 mil M» son 3.900 millones de pesos y «$ 29,2 M» son 29,2 millones.
- Todos los ejemplos usan datos ficticios: placas como AAA000 o BBB111, comparendos como
  00000000000000000001 y la empresa «Empresa de ejemplo S.A.S.». Ninguno corresponde a una persona o vehículo real.
- La marca **[Pendiente de validar por QA]** señala un paso o un comportamiento que se tomó del código y que no se
  vio funcionar en pantalla durante el recorrido. El equipo QA lo confirma o lo corrige antes de publicar el manual.
- **[Campo a completar por el PO]** señala un dato que el responsable del producto debe llenar antes de publicar,
  como los contactos de escalamiento.
- «La plataforma» o «el sistema» designa todo lo que ocurre de forma automática.

## Roles en una línea

| Rol | Qué puede hacer |
|---|---|
| Usuario | Consulta todo lo de su empresa, descarga informes y puede pedir que se pague un comparendo. No cambia datos. |
| Administrador | Lo anterior, y además genera y envía derechos de petición, carga archivos, registra pagos, aprueba y administra las cuentas de rol usuario de su empresa. |
| Superusuario | Todo lo anterior, administra cuentas de cualquier rol y puede aprobar lo que él mismo pidió o generó. |

Además del rol, cada cuenta es de una empresa o de la plataforma. Una cuenta de la plataforma (sin empresa) elige
en la barra superior qué empresa ver y, si administra, crea empresas y edita el directorio de secretarías.

El detalle está en el [manual de administración](administracion.md).

## Cómo se regenera el manual con capturas

1. Una copia local de la base con los datos anonimizados (empresa «EMPRESA DE EJEMPLO S.A.S.», placas sintéticas,
   referencias de contrato ficticias, sin membrete ni firma y sin nombres de personas reales). Nunca la base de
   producción ni una copia sin anonimizar: el PDF lo descargan usuarios de todas las empresas.
2. La plataforma corriendo contra esa copia en `http://localhost:PUERTO`.
3. `MANUAL_URL=http://localhost:PUERTO MANUAL_CLAVE_ARCHIVO=<clave de las cuentas qa> CHROMIUM=<navegador> node scripts/manual/capturas.mjs`
   entra con cada rol y deja las capturas en `docs/manual/capturas`. Lo que no logra capturar lo informa: es un paso del
   manual que no coincide con la pantalla.
4. `CHROMIUM=<navegador> MANUAL_VERSION=<commit> node scripts/manual/generar.mjs` arma `server/assets/manual-del-sistema.pdf`
   y avisa si una captura no encontró el título donde va.
