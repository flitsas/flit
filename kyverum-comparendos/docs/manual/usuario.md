# Manual de usuario

Seguimiento de comparendos. Versión del 20/11/2026.

Este manual explica cada pantalla de trabajo. Las convenciones (formato de fechas, comillas, la marca
**[Pendiente de validar por QA]**) están en el [índice](README.md).

## Contenido

1. [Antes de empezar](#1-antes-de-empezar)
2. [Tablero](#2-tablero)
3. [Comparendos (seguimiento)](#3-comparendos-seguimiento)
4. [Flota y ficha del comparendo](#4-flota-y-ficha-del-comparendo)
5. [Conductores](#5-conductores)
6. [Impuesto vehicular](#6-impuesto-vehicular)
7. [Pagos](#7-pagos)
8. [Puntos de fotodetección](#8-puntos-de-fotodetección)
9. [Estadísticas](#9-estadísticas)
10. [Derechos de petición](#10-derechos-de-petición)
11. [Cambio de infractor](#11-cambio-de-infractor)
12. [Recobro](#12-recobro)
13. [Aprobaciones](#13-aprobaciones)
14. [Secretarías de tránsito](#14-secretarías-de-tránsito)
15. [Plantilla de documentos](#15-plantilla-de-documentos)
16. [Fundamento legal](#16-fundamento-legal)
17. [Mensajes generales](#17-mensajes-generales)
18. [Control del activo y ficha del vehículo](#18-control-del-activo-y-ficha-del-vehículo)
19. [PESV: Plan Estratégico de Seguridad Vial](#19-pesv-plan-estratégico-de-seguridad-vial)

---

## 1. Antes de empezar

### Ingresar

1. Abra https://comparendos.kyverum.com en el navegador.
2. Escriba el correo y la contraseña que le entregó el administrador y pulse «Ingresar».
3. Si es su primer ingreso, la plataforma le pide cambiar la contraseña temporal. Vea el
   [manual de administración](administracion.md#4-contraseña-temporal-y-cambio-de-clave).

La sesión dura 12 horas. Después de ese tiempo la plataforma vuelve a pedir el ingreso.

### La barra superior

- **Menú principal**: Tablero, Estadísticas, Comparendos, Flota, Activos, PESV, Pagos, Recobro, Peticiones y Secretarías,
  cada una con su ilustración. En computador va en una segunda fila, debajo de la marca; en celular, en tres columnas.
  Conductores, Impuesto vehicular y Cambio de infractor se abren desde Flota; Puntos de fotodetección, desde
  Estadísticas.
- **Empresa**: si su cuenta es de una empresa, aparece su nombre fijo. Si es una cuenta de la plataforma, aparece una
  lista para elegir la empresa que quiere ver. Todo lo que ve y hace queda sobre esa empresa. Cada pestaña del
  navegador conserva su propia empresa: cambiarla en una pestaña no cambia las demás. Una pestaña nueva arranca con la
  última empresa elegida.
- **Tema claro u oscuro**: el botón con la luna o el sol cambia los colores de la pantalla.
- **Menú de la cuenta** (sus iniciales): Aprobaciones, Usuarios (solo administradores), Plantilla de documentos,
  Integraciones (solo administradores), Empresas (solo cuentas de la plataforma), Cambiar contraseña, tema y
  «Salir».

### Qué puede hacer cada rol

| Rol | En las pantallas de trabajo |
|---|---|
| Usuario | Ve todo lo de su empresa y descarga informes, Excel y PDF. Puede pedir el pago de un comparendo. No ve los botones que cambian datos ni «Verificar ahora». En el Tablero, las tareas le ofrecen «Ver» en lugar de «Enviar» o «Generar», y la de decisiones que esperan aprobación no le aparece. |
| Administrador | Todo lo anterior y además genera, envía y anula derechos de petición, carga archivos, registra pagos, aprueba, cambia la plantilla y usa «Verificar ahora». |
| Superusuario | Igual que el administrador y, además, puede aprobar lo que él mismo pidió o generó. |

El equipo QA comprobó cada rol con cuentas de prueba: el administrador de una empresa ve y gestiona todo lo de su
empresa y solo crea cuentas de rol usuario; el usuario solo consulta y puede «Solicitar el pago»; la cuenta de la
plataforma tiene además el selector de empresa y la pantalla Empresas.

### Cómo se leen las cifras

- **Pendiente**: el comparendo figura hoy por pagar en la fuente oficial de comparendos.
- **Resuelto**: dejó de figurar como pendiente. Puede ser porque se pagó o porque la autoridad lo retiró.
- **Exitoso** (o «Exitoso confirmado»): comparendo con derecho de petición enviado que dejó de figurar como pendiente
  y que cumple las tres condiciones del éxito confirmado (ver abajo). Solo los comparendos del seguimiento pueden ser
  exitosos.
- **Exitoso por confirmar**: dejó de figurar como pendiente, pero todavía no consta que haya sido por el derecho de
  petición. Se muestra aparte, con su propia cifra, y no suma al ahorro.
- **Ahorro**: valor de la sanción de los exitosos confirmados, es decir, lo que se dejó de pagar. El «ahorro por
  confirmar» es el de los exitosos por confirmar y se muestra separado.

### La regla del éxito confirmado

Un comparendo cuenta como exitoso, y su sanción como ahorro, solo si se cumplen las tres condiciones:

1. Consta que no se pagó (la verificación de pago dice «sin pago registrado»).
2. No tiene un cambio de infractor registrado (salvo uno rechazado), porque si el conductor lo asumió pudo dejar de
   figurar por el traslado.
3. La consulta por el NIT de la empresa ya no lo muestra pendiente.

Si falta alguna, queda como «Exitoso por confirmar» y la ficha dice cuál falta: «Aún no hay información de pago de
este comparendo», «La empresa registró el cambio de infractor al conductor» o «La consulta por NIT de la empresa
todavía lo muestra pendiente». Cuando la condición se cumple en una verificación posterior, pasa solo a exitoso.
- **Por pagar**: valor que hoy cobra la autoridad, que puede ser menor que la sanción si ya hubo un pago parcial.

---

## 2. Tablero

**Para qué sirve.** Es la pantalla de inicio. Muestra lo que hay que atender hoy, el total de lo pendiente de la
empresa y los resultados de los derechos de petición enviados.

**Quién la usa.** Todos los roles.

### Qué se ve, de arriba abajo

1. **Encabezado.** Dice «Verificación al día» o «Actualizando la información» y la hora de la última actualización.
   Si la información de pagos tiene un corte de hace más de una semana, lo dice al lado: «La información de pagos
   tiene corte al dd/mm/aaaa». Resume cuántos comparendos tiene la empresa y cuántos están en seguimiento. Si hay una
   verificación en curso, muestra una barra con «Actualizando: N de M vehículos». A la derecha está el anillo de
   **Efectividad**, que cuenta solo los exitosos confirmados.
2. **Para hoy.** Lista de frentes por atender, de lo más urgente a lo menos. Cada fila trae una cifra, una
   explicación y un botón que lleva a la pantalla donde se resuelve. Cuando trae un valor, lo acompaña de su rótulo
   («Por pagar:», «Ya abonado:», «Ahorro posible con el descuento:»). Si no hay nada, dice «Todo al día».
3. **Toda la empresa.** Total de comparendos pendientes y su valor, «Pendientes con derecho de petición», «Pendientes
   sin derecho de petición» y cuántos vehículos tiene la flota.
4. **Cifras del seguimiento.**
   - «Exitoso con derecho de petición»: los exitosos confirmados y su porcentaje sobre los verificados; debajo, cuántos
     más están por confirmar.
   - «Ahorro logrado»: el ahorro de los exitosos confirmados; debajo, el ahorro por confirmar.
   - «En proceso»: los que siguen pendientes y lo que suman por pagar. Si hay pendientes con derecho de petición en la
     flota que el seguimiento no tiene en proceso (ya no aparecen en la verificación por placa o aún no se verifican),
     lo dice aquí.
   - «En seguimiento, en total»: todos los comparendos con derecho de petición enviado, incluidos exitosos, por
     confirmar y pagados.
5. **Mapa interactivo.** Resultados por secretaría de tránsito. El tamaño del punto es la cantidad de comparendos y
   el color, la proporción de exitosos. Tiene vistas por región y una lista de secretarías.
6. **Fundamento legal.** Resumen de por qué el derecho de petición retira un comparendo, con enlace al fundamento.
7. **Línea de tiempo.** Derechos de petición por mes del primer envío y cuántos resultaron exitosos. «Ver como tabla»
   muestra las mismas cifras en una tabla.
8. **Últimas verificaciones.** Los siete comparendos verificados más recientemente, con su estado («Exitoso»,
   «Exitoso por confirmar», «En proceso», entre otros).
9. **Por infracción, Antigüedad e Insistencia.** Barras por código de infracción, por tiempo entre la infracción y el
   primer envío, y por número de envíos de cada comparendo.

### Las tareas de «Para hoy»

| Tarea | Qué significa | A dónde lleva |
|---|---|---|
| Peticiones con el término vencido sin respuesta | Pasaron 15 días hábiles sin respuesta desde el envío o desde la última insistencia | Derechos de petición, enviados, término vencido |
| Comparendos en cobro coactivo | Tienen riesgo de embargo; muestra el valor | Flota, en cobro coactivo |
| Vehículos con el seguro obligatorio o la revisión técnico-mecánica vencidos | Circular así genera comparendo e inmovilización | Flota, vehículos con documento vencido |
| Conductores con la licencia vencida | Conducir así es infracción | Conductores, licencias vencidas |
| Peticiones que vencen en tres días hábiles o menos | Si llega la respuesta, hay que registrarla | Derechos de petición, por vencer |
| Documentos que esperan los datos de quien firma | Sin esos datos los documentos salen con espacios en blanco | Derechos de petición |
| Decisiones que esperan aprobación | Documentos o pagos por aprobar | Aprobaciones |
| Comparendos de cámara con 50 % de descuento | El conductor puede asumirlos y pagar la mitad | Cambio de infractor |
| Derechos de petición generados, por enviar | Documentos listos que no se han enviado | Derechos de petición, generados |
| Documentos para autoridades sin canal para peticiones | No se sabe a dónde enviarlos | Secretarías, sin canal y con documentos por enviar |
| Comparendos nuevos sin derecho de petición | Ya tienen argumentos aplicables | Derechos de petición, por generar |
| Vehículos con un documento que vence en 30 días o menos | Seguro obligatorio o técnico-mecánica | Flota, vehículos por vencer |
| Vehículos que ya no figuran a nombre de la empresa | Posibles ventas; conviene revisarlos | Flota, vehículos de otro propietario |
| Comparendos con pago parcial | Se sigue cobrando un saldo: son casos para reclamar | Flota, con pago parcial |
| Comparendos con liquidación o pago en curso | Alguien inició su pago | Flota, con pago en curso |

Las tareas se recalculan cada dos minutos mientras la pantalla está abierta.

### Paso a paso: atender una tarea

1. En «Para hoy», lea la cifra y la explicación de la fila.
2. Pulse el botón de la derecha («Ver», «Enviar», «Generar», «Aprobar», «Trasladar», «Completar», «Insistir» o
   «Revisar»).
3. La plataforma abre la pantalla correspondiente con el filtro ya aplicado. Siga el paso a paso de esa sección.

### Paso a paso: descargar el informe general

1. Pulse «Informe general en PDF» en el encabezado.
2. El informe se abre en una pestaña nueva; desde ahí se guarda o se imprime.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «Aún no hay derechos de petición cargados» | La empresa todavía no tiene comparendos en seguimiento. Aparecen al registrar el primer envío de un derecho de petición. Las tareas y el total de la empresa sí se muestran. |
| «No fue posible cargar el tablero» | Recargue la página. Si se repite, vea [Mensajes generales](#17-mensajes-generales). |

### Preguntas frecuentes

- **¿Por qué la efectividad es baja si hay muchos comparendos en proceso?** La efectividad se calcula como exitosos
  confirmados sobre comparendos ya verificados. Un derecho de petición puede tardar meses en producir resultado; el
  tablero muestra el promedio de días entre el primer envío y el resultado.
- **¿Por qué hay exitosos «por confirmar»?** Porque dejaron de figurar, pero falta una de las tres condiciones del
  éxito confirmado. Lo más común es que la fuente de pagos todavía no tenga dato de ese comparendo. Vea
  [La regla del éxito confirmado](#la-regla-del-éxito-confirmado).
- **¿Las cifras de «Toda la empresa» y las del seguimiento son las mismas?** No. «Toda la empresa» incluye todos los
  comparendos pendientes de la flota. El seguimiento solo cubre los que tienen derecho de petición enviado.

---

## 3. Comparendos (seguimiento)

**Para qué sirve.** Lista los comparendos que tienen derecho de petición enviado y muestra en qué va cada uno.

**Quién la usa.** Todos los roles.

### Estados

| Estado | Qué significa |
|---|---|
| Sin verificar | Todavía no se ha consultado en la fuente oficial; no se supone ningún resultado |
| En proceso | Sigue pendiente y el seguimiento continúa |
| Con acuerdo de pago | La autoridad registra un acuerdo de pago |
| En cobro coactivo | La autoridad inició el cobro coactivo |
| Exitoso (confirmado) | Dejó de figurar y cumple la regla del éxito confirmado: es resultado del derecho de petición. Debajo dice «Sin pago registrado» |
| Exitoso por confirmar | Dejó de figurar, pero falta verificar el pago o la vía. Debajo dice «Pago sin verificar» o la fecha desde la que dejó de figurar |
| Pagado | Dejó de figurar porque se pagó; no cuenta como exitoso ni suma ahorro |

En la columna «Valor», un exitoso confirmado muestra el **ahorro**; un exitoso por confirmar, el **ahorro por
confirmar**; los demás, el valor **por pagar**. «Sin verificar» en el valor significa que aún no hay consulta. La regla
está en [La regla del éxito confirmado](#la-regla-del-éxito-confirmado).

### Paso a paso: buscar y filtrar

1. Abra «Comparendos» en el menú principal.
2. Use los botones rápidos «Todos», «Exitosos», «Por confirmar», «En proceso» o «Pagados».
3. Para afinar, escriba en el buscador un número de comparendo, una placa (por ejemplo AAA000) o el código de un
   derecho de petición, o elija una secretaría, una infracción o un estado en las listas. La lista de estados incluye
   también «En proceso (vigente, acuerdo o cobro)», «Exitoso confirmado» y «Exitoso por confirmar».
4. Para volver a la lista completa pulse «Quitar filtros».
5. Use «Anterior» y «Siguiente» para cambiar de página.

Al llegar desde el Tablero (un mes, una antigüedad o un número de envíos) el filtro ya viene puesto y se describe
junto a «Quitar filtros».

### Paso a paso: descargar

1. Aplique los filtros que necesite.
2. Pulse «Descargar en Excel». El archivo trae los mismos filtros de la lista.
3. Para el informe consolidado pulse «Informe general en PDF».

### Paso a paso: ver el detalle de un comparendo

1. Pulse el número del comparendo en la lista.
2. La ficha muestra el estado, el ahorro o el valor por pagar, la placa, la secretaría, el derecho de petición, la
   infracción y el número de envíos. Cada dato es un enlace que filtra la lista por ese valor.
3. La **línea de tiempo** muestra, en orden: la infracción, la notificación (o «Sin fecha de notificación
   registrada»), el envío del derecho de petición y cada envío de seguimiento o insistencia con su medio y su
   radicado, la respuesta de la autoridad con su sentido, las verificaciones (varias seguidas con el mismo resultado
   se agrupan en una sola) y el resultado. Las fechas que no tienen hora registrada se muestran solo como día.
4. Para un exitoso, un exitoso por confirmar o un pagado aparece además la **verificación de pago**, con la fecha de
   corte de esa información.
5. Si es un exitoso por confirmar, el encabezado dice «Exitoso por confirmar» con el «Ahorro por confirmar» y el valor
   de la sanción, y la línea de tiempo cierra con «Resultado: exitoso por confirmar» y la condición que falta.
6. «Informe en PDF» descarga el informe de ese comparendo.

### Paso a paso: verificar un comparendo en este momento (administrador)

Solo lo ven quienes gestionan la empresa, porque consulta la fuente oficial y guarda el resultado.

1. En la ficha del comparendo pulse «Verificar ahora».
2. Espere el mensaje «Verificación hecha en este momento. Resultado: [estado]».

Probado el 20/11/2026: respondió «Verificación hecha en este momento. Resultado: en proceso.», y un segundo intento
inmediato dio «Esta placa se acaba de verificar. Espera un minuto e inténtalo de nuevo.». El rol usuario no ve el botón.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «Ningún comparendo coincide con los filtros.» | Quite algún filtro. |
| «Esta placa se acaba de verificar. Espera un minuto e inténtalo de nuevo.» | Espere un minuto. |
| «Se alcanzó el tope de verificaciones por ahora.» | Inténtelo en unos minutos; la verificación automática sigue su curso. |
| «La verificación no se pudo completar.» | La fuente oficial no respondió. Inténtelo más tarde. |
| «Este comparendo no existe» | El enlace es de otra empresa o el número está mal. Vuelva al listado. |

### Preguntas frecuentes

- **¿Por qué un exitoso dice «Sin pago registrado»?** Porque la plataforma verificó que no registra pago; es una de
  las tres condiciones que respaldan que el resultado se debe al derecho de petición.
- **¿Un exitoso por confirmar puede pasar a exitoso?** Sí, solo, en cuanto una verificación posterior cumpla la
  condición que faltaba. También puede quedar como pagado si la fuente de pagos registra el pago.
- **¿Qué es «Sin valor de referencia» en el ahorro?** No se conoce el valor de la sanción de ese comparendo.

---

## 4. Flota y ficha del comparendo

**Para qué sirve.** Muestra todos los comparendos pendientes de los vehículos de la empresa, tengan o no derecho de
petición, y el estado de los documentos de cada vehículo.

**Quién la usa.** Todos los roles consultan. Agregar vehículos, cargar o editar vencimientos y quitar vehículos es
del administrador.

### Pestañas y cifras

| Pestaña | Qué cuenta |
|---|---|
| Vehículos | Vehículos de la flota, cuántos están verificados y cuántos tienen comparendos |
| Comparendos pendientes | Comparendos que hoy figuran por pagar y su valor |
| Sin derecho de petición enviado | Pendientes cuyo derecho de petición no se ha enviado, tenga o no documento generado |
| Resueltos | Comparendos que dejaron de estar pendientes durante el seguimiento: con pago registrado, con pago probable, sin pago y aún sin información de pago (las cuatro cifras suman el total) |

Desde el Tablero también se llega a vistas especiales: «En cobro coactivo», «Con pago parcial registrado», «Con
liquidación o pago en curso» y «Con derecho de petición enviado».

El panel de secretarías («Las 12 secretarías con más comparendos pendientes») muestra dónde se concentra la deuda,
con cifras de todos los pendientes. Al pulsar una secretaría se filtra la lista que está viendo.

Debajo de los filtros, la línea de conteo dice qué está viendo y su valor (por ejemplo «N comparendos pendientes sin
derecho de petición enviado · $ X por pagar»; en Resueltos, «que se cobraban»; en pago parcial, «de saldo por
pagar»).

### La columna «Qué conviene»

Para cada comparendo pendiente la plataforma sugiere un paso y qué tan sólido es el caso:

| Sugerencia | Cuándo aparece |
|---|---|
| Insistir (urgente) | El derecho de petición se envió y el término venció sin respuesta |
| Esperar la respuesta | El derecho de petición está en término |
| Revisar la respuesta | La autoridad respondió y el comparendo sigue pendiente |
| Reclamar el saldo | Ya tiene un pago parcial y solo se cobra el saldo |
| Enviar el derecho de petición | El documento está generado y falta enviarlo |
| Pedir su eliminación | Hay un argumento de fondo (prescripción, caducidad, propietario no infractor, sin ubicación autorizada) o de culpa no probada |
| Pedir los documentos | Solo hay argumentos de procedimiento |
| Evaluar el pago | Infracción de seguro obligatorio o técnico-mecánica, por la que el propietario responde aunque no conduzca |
| Sin acción por ahora | Todavía no aplica ningún argumento; se revisa en cada verificación |

La solidez se muestra como «Caso sólido», «Caso medio» o «Caso débil». «Urgente» aparece cuando el comparendo está en
cobro coactivo o el término venció.

### Estados que pueden aparecer en la lista

«Pendiente» (o el estado que informe la autoridad), «Pagado», «Probable pago: tenía liquidación generada», «Probable
pago del saldo», «Salió sin pago registrado» y «Resuelto». Si hubo pago parcial, debajo dice «Ya se pagaron $ X; se
cobra el saldo».

### Paso a paso: consultar los comparendos de un vehículo

1. Abra «Flota».
2. Escriba la placa en el buscador (por ejemplo AAA000).
3. Pulse el número de un comparendo para abrir su ficha.

### Paso a paso: agregar vehículos (administrador)

1. Pulse «Agregar vehículos».
2. Cargue un archivo de Excel, CSV o texto con las placas, o péguelas separadas por espacios, comas o renglones. Del
   archivo se toman las celdas que son placas, en la columna que estén; el archivo no sale de su equipo.
3. Revise la cantidad de placas válidas encontradas; la plataforma avisa lo que no es placa y lo repetido.
4. Pulse «Agregar a la flota».
5. Lea el resultado: cuántas placas son nuevas y cuántas ya estaban. Sus comparendos aparecen después de la siguiente
   verificación.

Límite: 5.000 placas por envío; las listas más largas se envían solas por tandas.

### Paso a paso: documentos de los vehículos (seguro obligatorio y técnico-mecánica)

1. Abra la pestaña «Vehículos».
2. Use los filtros «Con un documento vencido», «Vencen en 30 días o menos», «Ya no figuran a nombre de la empresa» y
   «Sin datos de vencimiento».
3. Cada fila muestra las dos fechas de vencimiento y cuánto falta o hace cuánto vencieron.

La plataforma verifica los documentos de la flota de forma progresiva: cada noche avanza por tandas y vuelve a
verificar cada vehículo al menos una vez por semana. También se pueden cargar desde un archivo:

1. Pulse «Cargar vencimientos» (administrador).
2. Suba un Excel o CSV con la placa y las fechas de vencimiento del seguro obligatorio y de la revisión
   técnico-mecánica.
3. Revise cuántos vehículos encontró y de qué columnas tomó cada fecha.
4. Si quiere, marque «Agregar a la flota las placas del archivo que aún no estén».
5. Pulse «Cargar N vehículos». Una fecha vacía en el archivo no borra la que ya estaba.

Para corregir un vehículo a mano: «Editar documentos», cambie las fechas y «Guardar». Dejar una fecha vacía la borra.

### Paso a paso: constancias y descargas

1. En la pestaña «Vehículos», pulse «Constancia de la flota en PDF» o «Estado de la flota en Excel».
2. En cada vehículo, «Constancia en PDF» descarga la constancia de esa placa.
3. En las demás pestañas, «Descargar en Excel» baja exactamente los comparendos que se ven: la pestaña, la búsqueda y
   los filtros de secretaría, infracción y cámara que tenga puestos.

### Paso a paso: quitar un vehículo (administrador)

1. En «Vehículos», ubique la placa.
2. Pulse «Quitar de la flota» y confirme «Sí, quitar». El vehículo deja de vigilarse.

### La ficha del comparendo

Se abre al pulsar un comparendo en Flota, Peticiones, Conductores, Recobro o Cambio de infractor.

1. **Encabezado**: estado, número, infracción, valor por pagar, valor de la sanción y, si lo hay, lo ya pagado.
2. **Qué conviene hacer**: la sugerencia, su razón, la solidez y un botón con el paso siguiente («Generar el
   derecho de petición», «Ir a enviarlo», «Ir a insistir» o «Ver su seguimiento»).
3. **Datos**: placa (lleva a la ficha del vehículo en Estadísticas), autoridad y cómo recibe, infracción, contrato
   vigente en la fecha (si hay contratos cargados), cambio de infractor (si aplica, con los días de descuento que
   quedan), lugar de la infracción, fecha y derecho de petición.
4. **Autorización de la cámara** (solo comparendos de cámara): cruza el comparendo con el registro público de
   ubicaciones autorizadas. Puede decir que la autoridad no tiene ubicaciones autorizadas, que ninguna estaba vigente
   ese día, que ninguna estaba autorizada para esa infracción, o cuántas ubicaciones podían detectarla ese día. Los
   tres primeros casos son argumento de fondo.
5. **Línea de tiempo**: infracción, notificación, resolución, cobro coactivo, ingreso a la plataforma, pagos en
   curso, derecho de petición, respuesta y última verificación.
6. **Argumentos**: lo que se puede alegar, con su letra, lo que se pide y la norma. Cada uno tiene un enlace a
   «Fundamento».

### Paso a paso: solicitar el pago de un comparendo

Cualquier rol puede pedirlo; lo aprueba otra persona que administre la empresa.

1. En la ficha del comparendo pulse «Solicitar el pago».
2. Si quiere, escriba por qué conviene pagarlo.
3. Pulse «Solicitar el pago».
4. El botón cambia a «Pago solicitado: espera aprobación». La decisión se toma en [Aprobaciones](#13-aprobaciones).
   El pago en sí se hace por el canal de la autoridad.
5. Cuando se decide, la ficha muestra si el pago se aprobó o se rechazó, por quién, cuándo y la nota. Si se rechazó,
   aparece «Solicitar el pago de nuevo».

Si la empresa ya registró el pago del comparendo (en [Pagos](#7-pagos)), la ficha muestra «Pago registrado por la
empresa» con la fecha, el valor y quién lo registró, y no ofrece pedirlo otra vez, para no pagarlo dos veces. Con un
pago aprobado la sugerencia ya no es insistir; con un pago registrado, es esperar a que la fuente lo confirme.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «No se encontró ninguna placa en el archivo.» | Revise que el archivo tenga placas válidas. |
| «Agrega como máximo 5.000 placas por vez.» | Divida la lista. |
| «No se encontraron placas con fechas de vencimiento en el archivo.» | Revise los títulos de las columnas. |
| «N placas del archivo no están en la flota y no se cargaron.» | Márquelas para agregarlas o agréguelas antes. |
| «Ese comparendo ya tiene una solicitud de pago.» | Ya hay una pendiente o aprobada; revísela en Aprobaciones. |
| «Tu cuenta es de consulta: no puede hacer cambios.» | Pida la acción a un administrador. |

### Preguntas frecuentes

- **¿Por qué hay vehículos que «ya no figuran a nombre de la empresa»?** Según el registro de tránsito el vehículo
  está a nombre de otro propietario. Conviene confirmar si se vendió y quitarlo de la flota.
- **¿Qué es «pago probable»?** El comparendo dejó de figurar y tenía una liquidación generada o solo se cobraba el
  saldo; es probable que se haya pagado, aunque no hay registro del pago.

---

## 5. Conductores

**Para qué sirve.** Atribuye cada comparendo al conductor que tenía el vehículo el día de la infracción y controla el
vencimiento de las licencias. Los conductores se identifican con el código interno de la empresa: la plataforma no
guarda nombres ni documentos.

**Quién la usa.** Todos consultan; cargar y quitar es del administrador.

### Cifras

| Tarjeta | Qué cuenta |
|---|---|
| Conductores | Conductores cargados y vehículos asignados hoy |
| Comparendos atribuidos | Pendientes atribuidos a un conductor, y cuántos no tienen conductor en su fecha. Sin conductores cargados dice «Se atribuyen al cargar los conductores y sus vehículos» |
| Licencias vencidas | Conductores que no deberían conducir |
| Por vencer | Licencias que vencen en los próximos 30 días |

En los recorridos en producción la empresa no tenía conductores cargados; la lista con datos se describe a partir del
código.

### Paso a paso: cargar conductores (administrador)

1. Prepare un Excel o CSV con una fila de títulos que incluya la placa, el código interno del conductor (por ejemplo
   «Código conductor») y la fecha de inicio de la asignación. Opcional: fecha de fin, categoría y vencimiento de la
   licencia.
2. Pulse «Cargar conductores» y elija el archivo.
3. Revise el resumen: asignaciones, código tomado, licencias, filas que no se cargan (traen un nombre o un documento
   en vez del código) y filas incompletas.
4. Pulse «Cargar».

Solo viajan a la plataforma la placa, el código, las fechas y la licencia. Un código con cinco o más cifras seguidas
se descarta porque podría ser una cédula.

### Paso a paso: ver los comparendos de un conductor

1. Busque por código o placa.
2. Pulse «Ver comparendos» en el conductor.
3. Pulse un número para abrir la ficha del comparendo.

### Paso a paso: quitar un conductor (administrador)

1. Pulse «Quitar» y confirme. Sus comparendos quedan sin conductor.

### Datos del tenedor

El botón «Datos del tenedor» guarda, cifrados, el tipo y número de documento y el nombre de la persona que tiene el
vehículo en leasing, solo para conocer el impuesto que se factura a su nombre. Se guarda con la autorización del banco
sobre los datos de sus clientes, confirmada el 18/11/2026; cada consulta y cada cambio quedan registrados. Si el
cifrado no está disponible, al guardar aparece «No fue posible guardar los datos del tenedor en este momento».

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «El archivo debe tener una fila de títulos con la placa y el código interno del conductor» | Agregue la fila de títulos. |
| «La columna [título] trae nombres o documentos, no códigos internos: no se carga nada.» | Use el código que la empresa le da a cada conductor. |
| «No se encontraron filas con placa, código del conductor y fecha de inicio.» | Revise que las tres columnas tengan datos. |

### Preguntas frecuentes

- **¿Cómo sabe la plataforma quién conducía?** Por la asignación: el conductor que tenía la placa entre la fecha de
  inicio y la de fin que incluyen el día de la infracción.

---

## 6. Impuesto vehicular

**Para qué sirve.** Muestra lo pagado, lo pendiente y lo que está en cobro del impuesto de cada vehículo, en el
departamento donde está matriculado.

**Quién la usa.** Todos consultan; cargar estados de cuenta y actualizar una placa es del administrador.

### Cifras

| Tarjeta | Qué cuenta |
|---|---|
| Con impuesto pendiente | Vehículos que deben, el valor por pagar y cuántos aún no tienen valor confirmado |
| En cobro coactivo | Vehículos con proceso fiscal abierto |
| Al día | Vehículos sin deuda y lo pagado en el año |
| Sin información | Vehículos particulares sin estado de cuenta |

Los vehículos de servicio público no pagan este impuesto; aparecen aparte con el enlace «N vehículos de servicio
público: no pagan este impuesto».

### Situaciones de cada vehículo

«Debe $ X», «N vigencias pendientes», «Cobro coactivo», «Al día», «Sin impuesto a nombre de la empresa», «Sin
información» y «Servicio público: no aplica». Si la última consulta falló, aparece «No se pudo actualizar la última
vez».

En los estados de cuenta, «Cancelado» significa pagado; «No pagado», «Sin cancelar» o «Por cancelar» significan deuda.
Los vehículos con vigencias cargadas por archivo aparecen aunque todavía no se conozca su departamento de
matrícula.

### Departamentos con consulta automática

Al 19/11/2026 la plataforma consulta en línea 12 departamentos: Antioquia, Bogotá, Bolívar, Boyacá, Caquetá, Cesar,
Córdoba, Cundinamarca, Norte de Santander, Santander, Tolima y Valle del Cauca. Para los demás el estado de cuenta se carga desde un archivo.

### Paso a paso: consultar un vehículo

1. Abra «Flota» y pulse «Impuesto vehicular».
2. Filtre por departamento o pulse una tarjeta.
3. Escriba la placa en el buscador.
4. Pulse «Ver vigencias»: aparece cada año con estado, fecha y valor pagado, avalúo, saldo, formulario de pago y, si
   lo hay, proceso fiscal.

### Paso a paso: actualizar una placa en este momento (administrador)

1. Pulse «Actualizar» en la fila del vehículo (solo aparece si su departamento tiene consulta automática).
2. Espere el mensaje con el número de vigencias y si está al día.

Probado el 19/11/2026 en producción con placas de Caquetá, Santander y Tolima: el aviso dice, por ejemplo,
«KRP339 actualizado: 5 vigencias, 1 pendiente.» y las cifras de arriba cambian en el mismo momento.

### Paso a paso: cargar un estado de cuenta (administrador)

1. Prepare un Excel o CSV con una fila de títulos que incluya la placa y la vigencia (el año). Opcional: valor,
   estado y fecha de vencimiento.
2. Pulse «Cargar estado de cuenta» y elija el archivo.
3. Revise cuántas vigencias encontró y cuántas tienen saldo.
4. Pulse «Cargar». Solo se cargan placas de la flota.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «PLACA: no hay impuesto registrado a nombre de la empresa en DEPARTAMENTO.» | El portal del departamento no tiene el vehículo a nombre de la empresa. Revise si está a nombre de otra sociedad. |
| «Demasiadas actualizaciones seguidas.» | Espere unos minutos. |
| «Ninguna placa del archivo está en la flota de la empresa.» | Agregue los vehículos a la flota antes. |
| «Todavía no se conoce el departamento de matrícula de los vehículos de la flota.» | Se conoce tras la verificación nocturna de documentos. |

### Preguntas frecuentes

- **¿Por qué un vehículo dice «Valor por confirmar»?** Algunos portales solo dan el valor al liquidar, y liquidar
  crea una declaración. La plataforma no lo hace sin instrucción.

---

## 7. Pagos

**Para qué sirve.** Separa los comparendos del seguimiento según su información de pago, muestra el historial de
pagos conocidos y permite a la empresa registrar los que pagó. Un comparendo pagado no cuenta como exitoso.

**Quién la usa.** Todos consultan; registrar y quitar pagos es del administrador.

### Pestañas

| Pestaña | Qué cuenta |
|---|---|
| Pagados | Registran pago |
| Sin pago registrado | No registran pago; dice cuántos de ellos dejaron de figurar sin pago |
| Sin información | Aún sin información de pago; dice cuántos dejaron de figurar y quedan por confirmar hasta saber si se pagaron |

El encabezado dice la fecha de corte de la información de pagos y la última verificación. Al abrir la pantalla sin
elegir pestaña, se abre la primera que tiene comparendos.

### Historial

- Comparendos pagados con descuento por curso y la fecha del más reciente.
- Pendientes con pago parcial: lo pagado y el saldo que se cobra.
- Pagos registrados por la empresa.
- Comparendos que dejaron de estar pendientes y cuántos con pago conocido.
- Barras con los pagos con curso por año.

### Paso a paso: registrar pagos (administrador)

1. Pulse «Registrar pagos».
2. Pegue un comparendo por renglón. Después del número puede poner la fecha (dd/mm/aaaa) y el valor. Ejemplo:
   `00000000000000000001 15/10/2026 450.000`. Sirve copiar columnas desde una hoja de cálculo. Si un comparendo se
   repite, cuenta el último renglón.
3. Pulse «Registrar pagos».
4. Lea el resultado y la lista «Qué pasó con cada renglón». Cada renglón dice una de tres cosas:
   - «Registrado. Ya no figuraba pendiente: queda como pagado.»
   - «Registrado. Sigue pendiente en la fuente hasta que confirme el pago; su ficha muestra que la empresa ya lo
     pagó.»
   - «No se registró: no es un comparendo de esta empresa.»

   El resultado también avisa los renglones repetidos y las fechas o valores descartados. Se descarta un valor que
   parece un monto pero no es válido (por ejemplo, negativo); una palabra que no es fecha ni monto simplemente se
   ignora.

Máximo 5.000 pagos por vez.

### Paso a paso: quitar un pago registrado por error (administrador)

1. Baje a «Registrados por la empresa».
2. Pulse «Quitar» en el comparendo y confirme. Si el comparendo era exitoso, vuelve a contar como exitoso.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «No se encontró ningún número de comparendo en lo que pegaste.» | El número debe tener entre 15 y 22 dígitos. |
| «[N] pagos quedaron sin fecha porque la fecha no existe o es futura.» | Corrija la fecha y vuelva a pegar esos renglones. |
| «[N] pagos quedaron sin valor porque el valor no es válido.» | Corrija el valor y vuelva a pegar. |
| «Registra máximo 5.000 pagos a la vez.» | Divida la lista. |

### Preguntas frecuentes

- **¿Por qué un exitoso pasa a pagado al registrar su pago?** Porque si se pagó, el resultado no se debe al derecho
  de petición y no suma ahorro.

---

## 8. Puntos de fotodetección

**Para qué sirve.** Muestra dónde las cámaras sancionan más a la flota, para advertir a los conductores.

**Quién la usa.** Todos los roles. Se abre desde Estadísticas, pestaña «Puntos de cámara».

### Cifras

«Comparendos de cámara, pendientes y resueltos» y su valor en sanciones (incluye los que ya dejaron de estar
pendientes), vehículos sancionados, autoridades que han sancionado con cámara y puntos autorizados que podían operar en
esas fechas. En el detalle de cada autoridad, la descripción de cada infracción aparece completa en su primera
oración.

### Paso a paso: revisar una autoridad

1. En «Autoridades que más sancionan con cámara», pulse una autoridad (las 15 primeras están en barras; las demás,
   en la lista «Otra autoridad»).
2. Se abre su detalle: comparendos y valor, cuántos siguen pendientes, lo que más sanciona, los vehículos más
   sancionados, los últimos doce meses y sus puntos autorizados.
3. «Ver los N pendientes» lleva a Flota filtrada por esa autoridad y por cámara.
4. «Aviso de esta autoridad» descarga un aviso en PDF para los conductores.

### Paso a paso: los puntos con más comparendos

1. Sin elegir autoridad, baje a «Los puntos con más comparendos».
2. Cada punto muestra dirección, municipio, velocidad máxima, infracciones que detecta, tecnología y estado.
3. «Ver en el mapa» abre la ubicación en un mapa externo.

### Qué significa la cifra de cada punto

Si se conoce el lugar de la infracción, el comparendo va a su punto exacto. Si no, y la autoridad tenía un solo punto
autorizado para esa infracción ese día, se le atribuye «con certeza». Si tenía varios, se reparte entre ellos como
estimación; por eso pueden aparecer cifras con decimales («53,6 comparendos estimados»).

### Descargas

«Puntos en Excel» y «Aviso para conductores» (PDF general).

---

## 9. Estadísticas

**Para qué sirve.** Vista gerencial de la cartera de comparendos y de la gestión jurídica.

**Quién la usa.** Todos los roles. La pestaña «Empresas» solo la ven las cuentas de la plataforma.

### Encabezado

Total por pagar, promedio por vehículo, ahorro logrado e infracciones de los últimos 30 días. «Informe gerencial en
PDF» descarga el informe.

### Pestañas

| Pestaña | Qué muestra |
|---|---|
| Resumen | Hallazgos principales: dónde se concentra la deuda, tendencia del último mes, vehículos con tres o más comparendos, comparendos que cumplen plazo este mes, cobro coactivo y comparendos evitables (seguro y técnico-mecánica). Cada hallazgo tiene un enlace. También la composición y la antigüedad de la cartera |
| Cartera | Tendencia por mes, autoridades con más deuda e infracciones más costosas |
| Plazos | Lo que cumple uno o tres años en los próximos seis meses (cuando se puede alegar caducidad o prescripción) y la deuda por edad |
| Gestión jurídica | Qué se alega en los documentos y el éxito del derecho de petición por autoridad (autoridades con cinco o más comparendos enviados) |
| Vehículos | Vehículos con más deuda y consulta por placa |
| Puntos de cámara | Abre Puntos de fotodetección |
| Empresas | Comparativo entre empresas (solo plataforma) |

En «Gestión jurídica» los resultados se separan en «Exitosos confirmados» y «Exitosos por confirmar» (dejaron de
figurar; falta verificar el pago o la vía), con la misma regla del Tablero. Cada panel dice al pie cómo se calculan sus
proporciones: la composición, por número de comparendos pendientes; la antigüedad, por valor por pagar; las
infracciones más costosas, las diez que suman más valor. La cifra «Últimos 30 días» del encabezado lleva a la
tendencia por mes en «Cartera».

### Paso a paso: consultar una placa

1. Abra la pestaña «Vehículos».
2. Escriba la placa (por ejemplo AAA000), o pulse un vehículo de la lista. Si la escribe con espacios o con guion
   (AAA-000), la plataforma la corrige sola.
3. Aparece lo que debe, ante quién y qué se ha gestionado.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «Aún no hay comparendos de esta empresa.» | Aparecen tras la primera verificación. |
| «Escribe la placa sin espacios ni guiones.» | Sale solo si lo escrito no puede ser una placa (por ejemplo, letras sueltas). Corrija la placa. |
| «La placa [placa] no tiene comparendos registrados para esta empresa» | La placa no tiene comparendos o no está en la flota. |

---

## 10. Derechos de petición

**Para qué sirve.** La plataforma revisa cada comparendo pendiente, determina qué argumentos legales le aplican y
arma el derecho de petición para cada autoridad de tránsito. Aquí se generan, se envían, se registran las
respuestas y se insiste cuando el término vence.

**Quién la usa.** Todos consultan y descargan. Generar, anular, registrar envíos, respuestas e insistencias y
completar los datos del peticionario es del administrador.

### Las tres etapas

| Etapa | Qué cuenta |
|---|---|
| Por generar | Comparendos pendientes con argumento aplicable que aún no tienen documento, por autoridad |
| Generados, por enviar | Documentos listos para descargar y enviar |
| Enviados | Documentos con envío registrado; sus comparendos ya están en el seguimiento |

La barra de avance dice qué porcentaje de los comparendos ya tiene documento y cuánto ya se envió.

### Los argumentos (glosario)

Cada argumento tiene una letra, la misma del anexo del documento. Al tocar una letra se ve qué se alega, cuándo
aplica, qué se pide y la norma, y la lista se filtra.

| Letra | Argumento | Cuándo aplica |
|---|---|---|
| A | Prescripción | Más de tres años desde la infracción sin mandamiento de pago notificado en ese plazo |
| B | Prescripción del cobro | Más de tres años desde el mandamiento de pago sin que se haya hecho efectivo el cobro |
| C | Caducidad | Más de un año desde la infracción sin decisión sancionatoria (seis meses si el hecho es anterior al 14/07/2017) |
| D | Propietario no infractor | Detectado por cámara, sin conductor identificado, en una infracción por la que la ley no hace responsable al propietario |
| E | Culpa no probada | Restricción, velocidad o semáforo detectados por cámara: el propietario solo responde si se prueba su culpa |
| F | Notificación | Detectado por cámara: la autoridad debe probar la validación, el envío y la entrega en los plazos |
| G | Autorización y señalización | Detectado por cámara: el equipo debía estar autorizado y el sitio señalizado |
| H | Calibración | Exceso de velocidad detectado por cámara: el medidor debía tener calibración vigente |
| I | Sin ubicación autorizada | En el registro público de ubicaciones autorizadas la autoridad no tiene ninguna que cubra esa fecha y esa infracción |
| J | Acreditar competencia | La autoridad no figura con ninguna ubicación autorizada en el registro público |

Un comparendo sin ningún argumento aplicable no se incluye; la pantalla dice cuántos hay en esa situación.

### Paso a paso: completar los datos de quien firma (administrador, una vez)

1. Pulse «Datos de quien firma» o «Completar datos».
2. Escriba el nombre de quien firma, en calidad de (por ejemplo, representante legal o apoderado), la dirección y la
   ciudad para notificaciones y el correo. El documento de identificación y el teléfono son opcionales.
3. Pulse «Guardar datos». Aparece «Quedaron guardados los datos de quien firma». Los documentos que aún no se envían
   los toman; si alguno estaba aprobado, vuelve a pedir aprobación.

Sin estos datos los documentos salen con espacios en blanco para llenarlos a mano.

### Paso a paso: generar los documentos (administrador)

1. En «Por generar», revise las autoridades y los argumentos de cada una.
2. Para una sola autoridad, pulse «Generar» en su fila. Para todas, pulse «Generar todos».
3. Lea la confirmación: cuántos documentos y cuántos comparendos. Cada documento agrupa hasta 250 comparendos.
4. Pulse «Generar».
5. La plataforma pasa a «Generados, por enviar» y resalta los recién creados con «Recién generado».

### Paso a paso: enviar un documento

1. Abra «Generados, por enviar».
2. Pulse «PDF» para descargar el documento.
3. Envíelo por el canal que indica el botón de la fila:
   - «Correo» abre el mensaje en su programa de correo con destinatario, copias, asunto y texto, pero sin el PDF:
     hay que adjuntarlo a mano antes de enviarlo.
   - «Ventanilla» abre la ventanilla virtual de la autoridad.
   - «Sin canal» indica que faltan los datos de contacto de la autoridad; lleva a Secretarías.
4. Cuando lo haya enviado, pulse «Registrar envío» (administrador).
5. Indique la fecha del envío, el medio (correo electrónico, ventanilla virtual, radicación presencial o correo
   certificado) y, si lo tiene, el número de radicado. El medio arranca en el que tiene la autoridad: correo
   electrónico si tiene correo, ventanilla virtual si solo tiene ventanilla.
6. Pulse «Registrar envío». Los comparendos del documento entran al seguimiento con su línea de tiempo.

**Papelería del envío.** Un documento enviado queda fijo con el membrete, la firma, el pie de página y los datos de
quien firma que había en el momento del envío: cambios posteriores de la plantilla o del firmante no lo alteran. El
escrito de insistencia, que es un documento nuevo con fecha de hoy, sale con la plantilla y el firmante vigentes.

Para registrar varios a la vez: marque las casillas (o «Seleccionar esta página»), pulse «Registrar envío» en la
barra inferior. Todos quedan con la misma fecha y medio; si cada uno tiene radicado propio, regístrelos uno por uno.

Si el documento supera el valor que exige aprobación, en lugar de «Registrar envío» aparece «Espera aprobación».

### Paso a paso: anular un documento generado (administrador)

1. Abra la fila del documento (flecha de la derecha) y pulse «Anular este documento», o marque varios y pulse
   «Anular» en la barra inferior.
2. Confirme. El documento se elimina y sus comparendos vuelven a «Por generar».

Solo se anulan documentos no enviados.

### Paso a paso: registrar la respuesta de la autoridad (administrador)

1. Abra «Enviados».
2. Pulse «Registrar respuesta» en el documento.
3. Indique la fecha de la respuesta y elija el sentido (favorable, parcialmente favorable, desfavorable o sin
   respuesta de fondo). El sentido no viene elegido: hay que escogerlo. Si quiere, escriba una nota.
4. Pulse «Guardar respuesta». La plataforma calcula si respondió dentro del término, y la respuesta aparece en la línea
   de tiempo de cada comparendo del documento.

Para corregir, vuelva a abrir «Respuesta»; «Quitar la respuesta» la retira después de confirmar con «Sí, quitar la
respuesta».

### Paso a paso: insistir cuando vence el término (administrador)

El término es de 15 días hábiles desde el envío (sin contar sábados, domingos ni festivos).

1. En «Enviados», pulse el filtro «Término vencido».
2. En el documento aparece «El término venció sin respuesta: corresponde insistir».
3. Pulse «Escrito de insistencia en PDF» y envíelo.
4. Pulse «Registrar insistencia», indique fecha, medio y, si lo tiene, el número de radicado que entrega la
   autoridad, y confirme. Queda como un nuevo envío en la línea de tiempo de sus comparendos.
5. Desde la insistencia corre un término nuevo de 15 días hábiles. «Corresponde insistir», y la tarea del Tablero,
   vuelven a aparecer solo cuando ese nuevo término vence sin respuesta.

El escrito de insistencia sale con la plantilla y el firmante vigentes el día en que se descarga.

### Filtros de «Enviados»

«Término vencido», «En término», «Vencen en 3 días hábiles o menos» y «Respondidas». Cada documento dice cuándo vence
el término o cuándo y en qué sentido respondió la autoridad.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «No hay comparendos pendientes por incluir.» | Ya todos tienen documento. |
| «El documento [código] necesita aprobación antes de enviarse.» | Pida la aprobación en Aprobaciones. |
| «La fecha del envío no puede ser anterior a la fecha en que se generó el documento.» | Corrija la fecha. |
| «La fecha del envío no puede ser futura.» | Corrija la fecha. |
| «La respuesta no puede ser anterior al envío, que fue el [fecha].» | Revise la fecha de la respuesta. |
| «Selecciona un elemento de la lista» (aviso del navegador junto al campo «Sentido») | Escoja el sentido en la lista antes de guardar. |
| «Solo se insiste en una petición enviada y sin respuesta, con fecha posterior al envío.» | Revise la fecha o si ya hay respuesta. |
| «Esa insistencia ya estaba registrada con esa fecha.» | No hace falta registrarla de nuevo. |
| «Tu cuenta no puede generar derechos de petición.» | Su rol es de consulta. |

### Preguntas frecuentes

- **¿Qué pasa con un documento generado si cambian los datos del comparendo?** Cada vez que se actualiza el registro
  de ubicaciones autorizadas, la plataforma pone al día los documentos no enviados: cambia argumentos, fechas y
  valores, saca los comparendos que ya no están pendientes y anula el documento que quede vacío. Un documento que
  cambia pierde su aprobación.
- **¿Puedo deshacer un envío registrado?** No hay botón para hacerlo. Pida apoyo a soporte.

---

## 11. Cambio de infractor

**Para qué sirve.** Muestra los comparendos de cámara que el conductor puede asumir, con el descuento que queda, y
lleva el control del trámite.

**Quién la usa.** Todos consultan y descargan. Registrar solicitudes, cambiar estados, generar la carta y radicar en la sede es del
administrador.

### Reglas que aplica la plataforma

- Solo comparendos de cámara, pendientes y sin resolución ni cobro.
- No aplica a seguro obligatorio (D02) ni revisión técnico-mecánica (C35).
- No aplica si pasó más de un año desde la infracción.
- Descuentos, contados desde la notificación (o desde la infracción si no hay fecha de notificación): 50 % hasta el
  día hábil 11 y 25 % hasta el día hábil 26. El conductor paga con descuento si hace el curso a tiempo.

### Vistas

«Con 50 % de descuento», «Con 25 % de descuento», «Ya sin descuento», «En trámite», «Trasladados» y «Rechazados». Cada
comparendo muestra el valor con descuento y los días hábiles que quedan, o «vence hoy».

### Cómo se hace el trámite fuera de la plataforma

La sección «Cómo se hace el cambio de infractor» lo explica en pantalla:

1. La empresa radica la solicitud en la sede electrónica oficial del trámite (botón «Ir a la sede electrónica»), con el
   NIT de la empresa, el número del comparendo y el documento del conductor.
2. El conductor entra con su propio usuario y acepta bajo juramento.
3. La autoridad de tránsito aprueba. El conductor hace el curso y paga con descuento.

### Paso a paso: registrar el avance del trámite a mano (administrador)

1. En «Con 50 % de descuento» (o la vista que corresponda), pulse «Registrar solicitud» en el comparendo, o marque
   varios y use «Registrar la solicitud».
2. Para quitar el registro, abra «En trámite» y pulse «Quitar».
3. Cuando el conductor acepte, en «En trámite» pulse «El conductor aceptó».
4. Cuando la autoridad apruebe, pulse «La autoridad aprobó» y confirme.
5. Si la autoridad lo rechaza, pulse «Rechazado». Desde «Rechazados», «Volver a intentar» lo devuelve a la lista.
6. En «Trasladados», «Devolver a en trámite» corrige una aprobación marcada por error.

La plataforma exige el orden del trámite: primero solicitado, luego aceptado y luego aprobado. «Rechazado» solo se
puede marcar desde solicitado o aceptado. «Rechazado», «Quitar» y «Volver a intentar» piden confirmar antes de
aplicarse. Un comparendo de seguro obligatorio (D02) o de revisión técnico-mecánica (C35) no se puede registrar.

### Paso a paso: carta para la autoridad (administrador)

Algunas autoridades piden una carta de la empresa con la aceptación del conductor.

1. Marque los comparendos de un mismo conductor y pulse «Carta en PDF», o pulse «Carta» en un comparendo («Nueva
   carta» si ya tiene una).
2. Escriba los datos del conductor: nombre, tipo y número de documento, licencia, categoría, correo, teléfono y
   dirección.
3. Pulse «Generar la carta en PDF». La carta se abre en otra pestaña, una por autoridad, con el membrete y la firma de
   la plantilla. El diálogo sigue abierto.
4. El diálogo avisa «La carta quedó guardada con el trámite» y ofrece «Abrir la carta» y el paso siguiente: «Registrar
   la solicitud» o, si la radicación está activa, «Radicar la solicitud» con el documento del conductor ya escrito.
5. Más adelante, el botón «Ver carta» del comparendo abre la carta guardada.

Cómo se guarda la carta:

- Queda unida al trámite de cada comparendo, en cualquier orden: si el comparendo ya tenía la solicitud registrada,
  al generarla; si no, al registrar o radicar la solicitud. Un cambio de estado posterior no la pierde.
- Se guarda cifrada porque lleva el nombre y el documento del conductor. Solo la abren los administradores de la
  empresa y cada apertura queda registrada.
- El conductor queda registrado para esa placa, cifrado, para que el sistema prepare la radicación sin volver a
  pedirlo.
- Si aparece «La carta se generó, pero no quedó guardada en la plataforma», descárguela desde la otra pestaña antes de
  cerrarla.

### Radicación automática en la sede electrónica

Con la autorización del banco, la plataforma puede radicar el cambio de infractor por la empresa. El panel «Sede
electrónica» aparece a los administradores de cada empresa y de la plataforma. La aceptación del conductor no la
hace la plataforma: el conductor la hace él mismo en la sede, con su propio usuario.

Cómo funciona:

1. **La cuenta de la empresa se guarda una vez.** Pulse «Guardar la cuenta de la empresa». El usuario es el NIT de la
   empresa sin dígito de verificación; escriba la contraseña de la cuenta de la empresa en la sede y pulse «Guardar y
   probar el ingreso». La contraseña se guarda cifrada y el sistema entra solo a la sede. Si la sede rechaza la cuenta,
   el sistema no vuelve a intentarlo solo, para no bloquearla: hay que guardarla de nuevo con «Cambiar la contraseña».
   «Quitar la cuenta» hace que el sistema deje de preparar y radicar solo.
2. **El conductor de cada placa se registra una vez.** Por archivo del banco, con «Conductores por placa»: un Excel o
   CSV con la placa, el tipo de documento (si falta, se toma cédula de ciudadanía), el número de documento y, si se
   quiere, el nombre. «Descargar un ejemplo» baja un archivo modelo. Si una placa ya tenía conductor, se reemplaza.
   También se puede escribir a mano en la fila del comparendo que no tiene conductor, en la carta o al radicar. En
   todos los casos se guarda cifrado y se recuerda para los próximos comparendos de esa placa.
3. **Cada día a las 6:00 el sistema prepara el lote.** Valida en la sede, sin radicar nada, los comparendos con
   descuento que tienen conductor, del más urgente al menos. «Preparar ahora» lo hace en el momento. El panel muestra
   la última preparación.
4. **Una persona revisa y confirma.** En «Lote para radicar» aparece cada solicitud validada con su placa, la autoridad,
   el conductor según la sede, el valor con descuento y el plazo. Desmarque las que no quiera radicar, marque la
   declaración bajo juramento y pulse «Radicar N solicitudes por $ X». Una solicitud radicada no se puede retirar.
5. **El sistema radica en segundo plano**, una por una («Radicando N solicitudes en segundo plano. Puedes salir de esta
   pantalla.»). Antes de cada una pregunta a la sede si ya existe, para no duplicar.
6. **Cada noche trae los estados** de las solicitudes en curso y completa el lugar de las infracciones.

Además, el panel muestra:

- «N comparendos con descuento no tienen conductor registrado», con un campo para escribir el documento en cada placa.
- «N comparendos no pasaron la validación de la sede», con el motivo de cada uno.
- «N solicitudes no se pudieron radicar», con el motivo; se vuelven a validar en la próxima preparación.

**Vía manual («Activar solo por ahora»).** Sin guardar la cuenta, una persona puede activar la radicación por un rato:
escribe la contraseña de la empresa y el código de seguridad de la imagen («Otro código» trae uno nuevo), y la
plataforma no guarda la contraseña. Mientras esté activa, en cada comparendo aparece «Radicar»: se escribe el
documento del conductor, se pulsa «Validar», se revisa el conductor que muestra la sede, se marca la declaración bajo
juramento y se pulsa «Radicar». También aparecen «Actualizar estados», «Completar el lugar de las infracciones» y
«Desactivar».

El panel «Sede electrónica» solo aparece cuando la plataforma tiene activada la radicación para la empresa; si no se
ve, la empresa lo pide a soporte.

**[Pendiente de validar por QA]** Radicar en la sede y confirmar el lote no se han ejecutado: falta la cuenta real de
la empresa en la sede.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «Hoy ningún comparendo de cámara está dentro de los plazos de descuento.» | No hay nada con descuento vigente. |
| «Ya pasaron los plazos de descuento.» | La solicitud se puede intentar, pero puede ser rechazada por fecha. |
| «Entra con el NIT de la empresa que estás viendo, sin dígito de verificación.» | Revise la empresa elegida en la barra superior. |
| «La radicación no está habilitada para tu cuenta.» | Su rol es de consulta; pida la radicación a un administrador. |
| «La sede rechazó la cuenta guardada. Vuelve a guardar la contraseña de la empresa.» | Guarde de nuevo la contraseña con «Cambiar la contraseña». |
| «El sistema lo intentará de nuevo en la próxima ronda.» | Falla pasajera de la sede; no hace falta hacer nada. |
| «El archivo debe tener una fila de títulos con la placa y el número de documento del conductor» | Use el archivo de ejemplo como modelo. |
| «No hay solicitudes listas para radicar» | Espere la preparación de la mañana o pulse «Preparar ahora». |
| «Tu cuenta es de consulta: no puede generar la carta.» | Pida la carta a un administrador. |

---

## 12. Recobro

**Para qué sirve.** Atribuye cada comparendo al contrato que estaba vigente para esa placa el día de la infracción y
controla lo que se le cobra al cliente y lo que ya se recuperó.

**Quién la usa.** Todos consultan; cargar contratos, cambiar estados, crear y revocar enlaces es del administrador.

En los recorridos en producción la empresa no tenía contratos cargados («Aún no hay contratos cargados»). La lista con
datos se describe desde el código.

### Estados del recobro

| Estado | Qué significa | A qué puede pasar |
|---|---|---|
| Por cobrar | Hay que cobrarlo al cliente | Cobrado al cliente, No se cobra |
| Cobrado al cliente | Se le cobró | Recuperado, o devolver a por cobrar |
| Recuperado | El cliente pagó | Devolver a cobrado |
| No se cobra | Se decidió no cobrarlo | Volver a por cobrar |
| Sin contrato en la fecha | El vehículo no tenía contrato cargado ese día, o no se conoce la fecha | No hay a quién cobrarlo |

### Paso a paso: cargar contratos (administrador)

1. Prepare un Excel o CSV con una fila de títulos con la placa, el número del contrato y las fechas de inicio y fin.
   Un contrato sin fecha de fin se toma como vigente. No se leen nombres ni documentos del cliente. En el diálogo,
   «Descargar un archivo de ejemplo» baja un CSV con los títulos que la plataforma reconoce y placas ficticias.
2. Pulse «Cargar contratos», elija el archivo y revise el resumen: avisa las filas con fecha de fin anterior al inicio
   y las filas repetidas. Si marca «Agregar a la flota las placas del archivo que aún no estén», esas placas entran a la
   flota con su contrato.
3. Pulse «Cargar N contratos». El resultado dice cuántos se cargaron y cuántas placas no estaban en la flota; el
   contrato de esas placas también queda cargado.

En la lista «Contratos por vehículo», «Ver comparendos» filtra los del contrato y «Quitar» lo borra después de
confirmar «¿Quitar este contrato?».

### Paso a paso: marcar el cobro

1. Elija el estado en los filtros y busque por contrato, placa o número.
2. Pulse el botón de la fila («Marcar cobrado», «Marcar recuperado», «No se cobra», «Devolver»).
3. Si la búsqueda trae entre 2 y 500 comparendos, aparece un botón para marcarlos todos a la vez. Para devolverlos hay
   que hacerlo uno por uno.

### Paso a paso: compartir con el cliente un enlace de solo lectura

1. En la lista de contratos, pulse «Enlace para el cliente».
2. Elija la vigencia (30, 90 o 180 días) y pulse «Crear enlace».
3. Copie el enlace en ese momento: por seguridad la plataforma no lo vuelve a mostrar.
4. Compártalo solo con el cliente de ese contrato. Con él ve los comparendos atribuidos al contrato y en qué va su
   cobro, sin cuenta y sin ver nada más de la empresa. También ve la **carpeta del vehículo para su Plan Estratégico
   de Seguridad Vial** (ver abajo).
5. Para cortar el acceso pulse «Revocar». Un enlace revocado o vencido deja de abrir en el acto.

Máximo cinco enlaces vigentes por contrato. La pantalla muestra cuántas veces se abrió cada enlace.

### Lo que ve el cliente con el enlace: la carpeta PESV del vehículo

En leasing y renting, el Plan Estratégico de Seguridad Vial de esos vehículos es del cliente, no de la empresa
(Resolución 40595 de 2022: cuentan en la flota de quien los tiene a su servicio). La carpeta le entrega al cliente lo
que la plataforma ya sabe de sus vehículos, solo de lo ocurrido mientras estuvieron bajo su contrato:

- Cuatro cifras que abren su parte: comparendos pendientes, documentos vencidos, impuesto pendiente y siniestros
  declarados.
- Pestañas: comparendos, documentos (seguro obligatorio, revisión y último kilometraje), infracciones por código del
  año (paso 20, literal k del reporte anual del PESV), impuesto por vigencia, siniestros declarados y mantenimiento.
- «Carpeta PESV en PDF» descarga, con el año elegido en la pestaña de infracciones (por defecto, el año anterior, que es
  el que se reporta): las cifras del contrato (de los comparendos, el total y el valor), los documentos, las infracciones
  por código del año, el impuesto por vigencia (si hay vigencias registradas), los siniestros declarados y los
  mantenimientos. La lista detallada de comparendos se consulta en la pestaña de la pantalla.

El cliente no ve costos de la empresa, códigos de conductor ni nada de otros contratos. Los lesionados de un siniestro
aparecen solo como cifras.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «La búsqueda trae más de 500 comparendos. Acótala e inténtalo de nuevo.» | Busque por un contrato o una placa. |
| «Ese contrato no está cargado.» | Cárguelo antes de crear el enlace. |
| «El enlace quedó revocado: ya no abre.» | Confirmación. |

---

## 13. Aprobaciones

**Para qué sirve.** Control interno: define desde qué valor un derecho de petición necesita el visto bueno de otra
persona antes de enviarse, y concentra las solicitudes de pago de comparendos.

**Quién la usa.** Todos ven lo pendiente. Definir la regla, aprobar y rechazar es del administrador. Nadie aprueba lo
que él mismo generó o pidió, salvo el superusuario.

Se abre desde el menú de la cuenta, «Aprobaciones».

### Paso a paso: definir la regla (administrador)

1. Pulse «Definir la regla» o «Cambiar la regla».
2. Escriba el valor en pesos, sin decimales (por ejemplo 5.000.000). Escriba 0 para exigir aprobación en todos los
   documentos; deje el campo vacío para no exigirla en ninguno.
3. Pulse «Guardar regla». Los documentos sin enviar que la regla cubra quedan marcados. Aflojar la regla después (subir
   el valor o dejar el campo vacío) no libera lo ya marcado: esos documentos siguen esperando aprobación.

### Paso a paso: aprobar documentos (administrador)

1. En «Derechos de petición», revise cada documento (puede abrir el PDF).
2. Pulse «Aprobar» y confirme, o «Aprobar los N» para aprobarlos todos. Una aprobación no se retira.
3. Si el documento lo generó usted, aparece «Lo generaste tú: lo aprueba otra persona».

### Paso a paso: decidir una solicitud de pago (administrador)

1. En «Pagos», revise el comparendo, quién lo pidió y, en su propia línea, el «Motivo».
2. Pulse «Aprobar» o «Rechazar».
3. El diálogo muestra el número del comparendo y su valor («por un valor que aún no se conoce» si no lo hay). Si
   quiere, escriba una nota para quien lo pidió y confirme. La decisión queda con su nombre y la fecha.
4. El pago se hace por el canal de la autoridad; la aprobación deja constancia de quién lo autorizó.

El historial «Últimas decisiones de pago» muestra las diez más recientes.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «No puedes aprobar documentos que tú mismo generaste, o ya estaban aprobados.» | Pida la aprobación a otra persona. |
| «No puedes decidir una solicitud tuya, o ya fue decidida.» | Pida la decisión a otra persona. |
| «Escribe el valor en pesos, sin decimales ni letras.» | Corrija el valor. |

---

## 14. Secretarías de tránsito

**Para qué sirve.** Directorio de a dónde se envía cada derecho de petición y dónde responde la autoridad. Es común a
todas las empresas.

**Quién la usa.** Todos consultan. Solo las cuentas de la plataforma que administran pueden editar.

### Qué muestra cada autoridad

Nombre, nombre oficial, código de organismo, su situación («Datos comprobados», «Por comprobar», «Sin canal para
peticiones» o «Sin datos de contacto»), correos (peticiones, notificaciones judiciales y los propios de la oficina de
tránsito con su uso), ventanilla virtual, dirección, teléfonos, el canal que indica la autoridad para radicar,
comparendos pendientes ante ella y documentos por enviar.

- **Canal para peticiones**: la autoridad lo tiene si hay un correo de peticiones, una ventanilla virtual o un correo
  propio de la oficina de tránsito. Una autoridad con solo correo judicial o dirección aparece «Sin canal para
  peticiones».
- **Teléfonos**: si hay varios, cada uno es su propio enlace para llamar.
- Las cuentas de empresa ven solo los datos de contacto y el canal de radicación. Las notas internas de cómo se
  averiguó cada dato solo las ve la plataforma.

### Paso a paso: buscar una autoridad

1. Abra «Secretarías».
2. Escriba el nombre o la ciudad, o use los filtros «Todas», «Con canal para peticiones», «Sin canal para peticiones»
   y «Sin canal y con documentos por enviar».
3. Pulse la cifra de pendientes para ver esos comparendos en Flota, o la de documentos para verlos en Peticiones.

### Paso a paso: editar los datos (plataforma)

1. Pulse «Editar» en la autoridad.
2. Complete nombre oficial, correo para peticiones, correo de notificaciones judiciales, correos propios de la oficina
   de tránsito (uno por renglón; después del correo puede escribir su uso por su nombre, por ejemplo
   `correo@dominio.gov.co Cobro coactivo`), ventanilla virtual, dirección, ciudad, teléfonos (varios separados por
   punto y coma), sitio web, canal indicado y notas internas. El canal indicado lo ven todas las empresas: escriba
   solo cómo pide la autoridad que se radique; lo que se averiguó y cómo va en las notas internas.
3. Marque «Datos de contacto confirmados» si los comprobó.
4. Pulse «Guardar datos». La plataforma confirma que se guardó. El nombre oficial sale como destinatario en los
   documentos y los correos de tránsito van en copia al preparar el correo.

Si un correo de tránsito trae un uso que la plataforma no conoce, no se guarda; el mensaje de error dice en qué renglón
está el problema. Los usos válidos son: Peticiones de tránsito, Comparendos, Cobro coactivo, Notificaciones de tránsito,
Fotodetección y Oficina de tránsito. A una cuenta de empresa que intente editar se le responde «Solo la plataforma edita
el directorio de secretarías».

---

## 15. Plantilla de documentos

**Para qué sirve.** Define el membrete, la firma y el pie de página que salen en todos los derechos de petición y
las insistencias de la empresa.

**Quién la usa.** Todos la ven; la cambia el administrador. Se abre desde el menú de la cuenta.

### Paso a paso: subir el membrete o la firma (administrador)

1. En «Membrete» o «Firma», pulse «Subir una imagen» (o «Cambiar la imagen»).
2. Elija una imagen PNG o JPG de hasta 400 KB. El membrete funciona mejor horizontal; la firma, sobre fondo blanco o
   transparente.
3. La plataforma muestra la vista previa y el mensaje «Membrete cargado: ya sale en los documentos» (o «Firma cargada: ya sale en los documentos»).
4. «Ver un documento» abre un derecho de petición pendiente de la empresa con el membrete, la firma y el pie actuales,
   para revisar cómo quedan antes de enviar.

Para quitarla: «Quitar» y confirme. Los documentos por enviar saldrán sin ella.

### Paso a paso: pie de página

1. Escriba una línea con la dirección, el teléfono o el sitio web de la empresa.
2. Pulse «Guardar el pie».

**Importante.** Cambiar o quitar el membrete, la firma o el pie de página cambia el contenido de los documentos que
aún no se han enviado. Por eso los que ya estaban aprobados pierden la aprobación y deben aprobarse de nuevo. Lo mismo
pasa al cambiar los datos de quien firma.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «La imagen debe ser PNG o JPG.» | Convierta la imagen. |
| «La imagen pesa más de 400 KB. Redúcela y vuelve a cargarla.» | Redúzcala. |
| «La imagen mide [ancho] por [alto] píxeles. Redúcela a [tamaño máximo]» | Reduzca sus dimensiones. |
| «Tu cuenta puede ver la plantilla. La cambia quien administra la empresa.» | Informativo para el rol usuario, que tampoco ve el botón «Datos de quien firma». |

---

## 16. Fundamento legal

**Para qué sirve.** Explica cómo actúa el derecho de petición sobre un comparendo: qué es y qué obliga a hacer, qué se
le pide a la secretaría, las causales por las que un comparendo deja de ser exigible y por qué el resultado demuestra
la efectividad.

**Quién la usa.** Todos los roles. Se abre desde el Tablero, desde Peticiones o desde los enlaces «Fundamento» de cada
argumento.

Causales que explica: prescripción a los tres años, caducidad al año, notificación indebida y propietario que no
conducía, cada una con su norma.

Es un resumen informativo y no reemplaza el concepto de un abogado.

---

## 17. Mensajes generales

| Mensaje | Qué significa y qué hacer |
|---|---|
| «Hay una versión nueva de la plataforma.» con el botón «Actualizar» | Se publicó una versión nueva. Pulse «Actualizar»; si no lo hace, la pestaña se actualiza sola al cambiar de pantalla. |
| «No fue posible conectar con la plataforma.» | Revise su conexión y pulse «Reintentar». |
| «No fue posible mostrar esta pantalla» | Revise la dirección o los filtros, vuelva al tablero o recargue la página. |
| «Ocurrió un error. Inténtalo de nuevo en unos minutos.» | Error interno. Si se repite, avise a soporte con la hora y la pantalla. |
| «Inicia sesión para continuar.» | La sesión venció (dura 12 horas). Ingrese de nuevo. |
| «Tu cuenta es de consulta: no puede hacer cambios.» | Su rol es usuario. Pida la acción a un administrador. |
| «La empresa elegida no existe o está inactiva. Elige otra en la barra superior.» | Solo cuentas de la plataforma: elija otra empresa. |
| «Aún no hay empresas creadas.» | Solo cuentas de la plataforma: falta crear la primera empresa. |
| «Lo que enviaste es demasiado grande. Divídelo en partes más pequeñas.» | Cargue el archivo en partes. |
| «El texto tiene caracteres que no se pueden guardar.» | Quite caracteres especiales copiados de otro programa. |
| «Esta página no existe» | La dirección está mal escrita. |

## 18. Control del activo y ficha del vehículo

Menú **Activos**. Reúne lo que la empresa necesita saber de cada vehículo como propietaria: qué riesgo tiene hoy y por
qué, qué debe cada contrato, sus siniestros y su mantenimiento, y los vehículos que ya no figuran a su nombre en el
registro de tránsito. No guarda personas: un siniestro registra cuántos heridos y fallecidos hubo, nunca quiénes, y el
conductor va por su código interno.

### Las cifras de arriba

Cada cifra es un botón que filtra; tocarla otra vez quita el filtro. Una cifra en cero queda apagada.

| Cifra | Qué cuenta | Qué hace al tocarla |
|---|---|---|
| Riesgo alto | Vehículos con algo que ya genera multa, pérdida o responsabilidad: documento vencido, cobro coactivo, impuesto en cobro coactivo, siniestro grave en 12 meses o vehículo que ya no figura a nombre de la empresa sin conciliar | Muestra solo esos vehículos |
| Riesgo medio | Vehículos con algo que hay que atender pronto: documento por vencer, comparendos pendientes, impuesto en mora, siniestros, situación por aclarar o, si la empresa carga contratos, vehículo sin contrato vigente | Muestra solo esos vehículos |
| Por conciliar | Vehículos que el registro de tránsito ya no muestra a nombre de la empresa y nadie ha conciliado | Abre la conciliación |
| Siniestros en 12 meses | Siniestros registrados con fecha del último año | Abre la vista de siniestros |

Debajo, en la vista de riesgo sin filtros, están los **indicadores del mes para la gerencia**. Cada uno lleva a la
lista que lo explica; si está en cero no se puede tocar.

| Indicador | Qué mide | Qué hace al tocarlo |
|---|---|---|
| Exposición por comparendos | Porcentaje de vehículos del inventario con comparendos pendientes, y su valor | Lista esos vehículos |
| Recobro al locatario | Porcentaje del valor atribuido a contratos que ya se recuperó del locatario | Abre Recobro |
| Siniestralidad | Siniestros de los últimos 12 meses por cada 100 vehículos del inventario | Abre la vista de siniestros |
| Documentos vencidos | Porcentaje de vehículos con seguro obligatorio o revisión técnico-mecánica vencidos | Lista esos vehículos |
| Activos sin control | Porcentaje de vehículos que no figuran a nombre de la empresa o están por aclarar | Abre la conciliación |
| Contratos con causal | Contratos con al menos un vehículo en riesgo alto. En el contrato de leasing, no pagar multas e impuestos ni mantener vigentes los documentos es incumplimiento que permite terminarlo | Abre el cumplimiento por contrato |

Debajo está el **costo conocido de los últimos 12 meses**, por rubro: sanciones de los comparendos del año, impuesto
pagado según los portales, siniestros (costo menos lo indemnizado) y mantenimiento.

En la vista de riesgo, el panel **Por qué** lista cada motivo con cuántos vehículos lo tienen. Tocar un motivo deja en
la lista solo los vehículos que lo tienen.

### Las vistas

- **Riesgo por vehículo**: de mayor a menor riesgo. Cada fila dice el nivel, los motivos (los tres primeros), el
  contrato vigente, lo que hay por pagar y el costo de 12 meses. La placa abre la ficha del vehículo.
- **Cumplimiento por contrato**: un renglón por contrato vigente con sus vehículos, el riesgo del más riesgoso, los
  comparendos por pagar, lo que falta cobrarle al locatario (abre Recobro con ese contrato), documentos vencidos,
  impuesto en mora y siniestros.
- **Siniestros**: resumen del último año (cuántos, graves, víctimas, costo e indemnizado) y la lista con su contrato.
- **Mantenimiento**: preventivos y correctivos del último año (cada cifra filtra) y la lista.
- **Conciliación del inventario**: tres grupos (ya no figuran a nombre de la empresa, por aclarar y fuera del
  inventario). Se puede conciliar un vehículo o varios a la vez marcando sus casillas.

### Paso a paso: conciliar vehículos (administrador)

1. En **Activos**, toque la cifra **Por conciliar** o la pestaña **Conciliación del inventario**.
2. Marque las casillas de los vehículos (o use **Conciliar** en una fila).
3. Pulse **Conciliar los elegidos**, elija la situación (vendido, traspasado a otra sociedad, dado de baja, por aclarar o
   en la flota) y, si ya no es de la empresa, la fecha desde la que no lo es.
4. Escriba una nota si hace falta, sin nombres ni documentos de personas, y pulse **Guardar situación**.

Un vehículo vendido, traspasado o dado de baja deja de contar en el riesgo de documentos; sus comparendos se siguen
viendo y, si tiene pendientes, aparece como riesgo medio.

### Paso a paso: registrar un siniestro o un mantenimiento (administrador)

1. En la vista **Siniestros** o **Mantenimiento**, o en la ficha del vehículo, pulse **Registrar siniestro** o
   **Registrar mantenimiento**.
2. Complete la fecha (no puede ser futura), el tipo y lo que sepa. En un siniestro con heridos o víctimas fatales hay
   que indicar cuántos. El conductor, si se sabe, va por su código interno.
3. Pulse el botón para guardar. Un mantenimiento con kilometraje queda también como lectura del odómetro.

### Paso a paso: cargar por archivo (administrador)

En **Activos** hay tres cargas: **Cargar datos de los vehículos** (marca, línea, VIN o chasis, fecha de entrega, valor y
kilometraje), **Cargar siniestros** (el archivo de la aseguradora) y **Cargar mantenimientos** (el del taller). Las
columnas se reconocen por su título; el archivo se lee en su equipo y se muestra cuántas filas se van a cargar antes de
confirmar. Lo ya cargado no se duplica y las placas que no están en la flota se informan y no se cargan.

### La ficha del vehículo

Se abre desde la placa en Activos o en Flota, pestaña Vehículos. Muestra:

- el **riesgo de hoy** con cada motivo;
- los **datos del activo** (marca, línea, clase, servicio, VIN, matrícula, entrega, valor, si sigue a nombre de la
  empresa y el conductor asignado hoy);
- el **contrato** vigente y su historia, el seguro obligatorio y la técnico-mecánica;
- los **comparendos** (pendientes, en cobro coactivo, total histórico, infracción más frecuente y lo recuperado del
  locatario);
- el **costo conocido** de 12 meses y el impuesto por vigencia;
- la **hoja de vida**: siniestros, mantenimientos y kilometraje (última lectura y kilómetros por mes cuando hay dos
  lecturas con un mes o más entre ellas).

Botones: **Constancia en PDF**, **Ver sus comparendos**, **Conciliar** y **Editar datos del activo** (estos dos, solo
administradores).

Marca, línea y VIN se llenan solos con el registro de tránsito en la verificación semanal, cuando están vacíos. Si la
empresa los escribe en **Editar datos del activo**, se respeta lo que escribió.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «Completa este campo» (aviso del navegador junto a la fecha) | Al conciliar como vendido, traspasado o dado de baja, escriba desde qué fecha el vehículo ya no es de la empresa. |
| «Un siniestro con víctimas fatales necesita el número de fallecidos.» | Escriba cuántos fallecidos hubo. |
| «El conductor va por su código interno (con algún número, sin espacios y sin parecer un documento).» | Use el código que la empresa le da al conductor, no su nombre ni su cédula. |
| «La fecha no es válida o es futura.» | Corrija la fecha. |
| «Una lectura anterior ya marca N km: el odómetro no retrocede.» | Revise el kilometraje o la fecha de la lectura. |
| «Ese mantenimiento ya está registrado para esa placa y esa fecha.» | Ya estaba; no hace falta registrarlo otra vez. |
| «El VIN tiene 17 letras y números, sin I, O ni Q.» | Corrija el VIN o déjelo vacío. |

---

## 19. PESV: Plan Estratégico de Seguridad Vial

Menú **PESV**. Lleva el PESV de la organización según la Resolución 40595 de 2022: los pasos que le aplican por su
nivel, el plan del año, las metas, los indicadores mínimos, los hallazgos y las infracciones por código que pide el
reporte anual. Los responsables se registran por cargo, nunca por nombre. Arriba se elige el **Año**; todo lo que se ve
y el reporte corresponden a ese año.

Los vehículos en leasing o renting son del PESV de quien los usa (el locatario), no del propietario: la pantalla lo
recuerda mientras la organización no registre sus propios datos.

### Las cifras de arriba

| Cifra | Qué cuenta |
|---|---|
| Nivel | Básico, estándar o avanzado. Lo define la misionalidad con los vehículos y conductores registrados en «Datos del PESV»; sin esos datos se calcula con la flota. |
| Pasos cumplidos | Los pasos marcados «Cumplido» sobre los que aplican a ese nivel, y cuántos están en curso. |
| Actividades atrasadas | Actividades del plan del año con la fecha programada vencida y sin ejecutar. |
| Hallazgos abiertos | Hallazgos sin cerrar, y cuántos ya pasaron su fecha límite. |

### Las partes del PESV

| Pestaña | Qué tiene |
|---|---|
| Los 24 pasos | Cada paso de la resolución agrupado en planear, hacer, verificar y actuar, con su estado (pendiente, en curso, cumplido o no aplica), el cargo responsable, la evidencia y la fecha de revisión. Los filtros de arriba cuentan por estado. |
| Plan anual | Las actividades programadas del año, con su paso, tipo, fecha y cargo responsable. Las de formación alimentan el indicador 11 y las de mantenimiento preventivo, el 10. |
| Metas | Las metas del año y el indicador que mide cada una. Al cierre se marcan alcanzadas o no; las alcanzadas sobre las definidas dan el indicador 4. |
| Indicadores | Los indicadores mínimos con su fórmula y las mediciones registradas por periodo. |
| Hallazgos y mejora | No conformidades y oportunidades de mejora con la acción preventiva o correctiva, la fecha límite y el cargo responsable. Las de auditoría alimentan el indicador 13. |
| Infracciones por código | Paso 20, literal k: los comparendos del año por código de infracción, cuántos tienen conductor identificado y su valor. Sale de los comparendos de la flota, no se digita. |

### Paso a paso: registrar los datos del PESV (administrador, una vez al año)

1. Toque **Datos del PESV**.
2. Elija la **Misionalidad** y escriba los **Vehículos del PESV**, **Conductores**, **Colaboradores** y
   **Contratistas** propios de la organización, y el **Cargo del líder del PESV** (el cargo, no el nombre).
3. Toque **Guardar datos**. El nivel y los pasos que aplican se recalculan.

### Paso a paso: actualizar un paso

1. En **Los 24 pasos**, toque **Actualizar** en el paso.
2. Elija el **Estado**, el **Responsable (cargo)**, la **Evidencia** (dónde está el soporte) y la fecha **Revisado el**.
3. Toque **Guardar paso**.

### Paso a paso: programar y ejecutar una actividad del plan

1. En **Plan anual**, toque **Programar actividad**.
2. Escriba la **Actividad**, elija el **Paso del PESV** y el **Tipo**, la **Fecha programada** y el **Responsable (cargo)**,
   y toque **Programar**.
3. Cuando se haga, toque **Marcar ejecutada hoy**. Si fue un error, **Deshacer**.

### Paso a paso: definir y evaluar una meta

1. En **Metas**, en el recuadro **Nueva meta**, escriba la meta, elija el **Indicador que la mide** y toque
   **Agregar meta**.
2. Al cierre del año, elija **Alcanzada** o **No alcanzada** en la meta.

### Paso a paso: registrar la medición de un indicador

1. En **Indicadores**, toque **Registrar medición** en el indicador.
2. Elija el **Periodo** y escriba el numerador y el **Denominador** que indica la fórmula.
3. Toque **Guardar medición**.

### Paso a paso: registrar y cerrar un hallazgo

1. En **Hallazgos y mejora**, toque **Registrar hallazgo**.
2. Elija el **Origen**, describa el **Hallazgo** y la **Acción preventiva o correctiva**, la **Fecha límite** y el
   **Responsable (cargo)**, y toque **Registrar hallazgo**.
3. Cuando la acción se cumpla, toque **Cerrar hoy**. Si hay que volver a abrirlo, **Reabrir**.

### Paso a paso: descargar el reporte anual

Toque **Reporte anual en PDF**. Sale el PESV del año elegido: nivel, pasos, plan, metas, indicadores, hallazgos e
infracciones por código, con el diseño de los demás documentos de la plataforma.

