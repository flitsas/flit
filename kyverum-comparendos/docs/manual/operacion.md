# Manual de operación

Seguimiento de comparendos. Versión del 18/11/2026.

Para quienes responden por la operación diaria y el soporte. Explica qué hace la plataforma sola, a qué hora, qué
hacer cuando un dato no llega y a quién acudir. Las convenciones están en el [índice](README.md).

## Contenido

1. [Tareas automáticas y horarios](#1-tareas-automáticas-y-horarios)
2. [Cómo saber que la información está al día](#2-cómo-saber-que-la-información-está-al-día)
3. [Qué hacer si un dato no llega](#3-qué-hacer-si-un-dato-no-llega)
4. [Copias de seguridad](#4-copias-de-seguridad)
5. [A quién escalar](#5-a-quién-escalar)

---

## 1. Tareas automáticas y horarios

Todas las horas son de Colombia. El servidor trabaja en hora de Colombia; se comprobó el 18/11/2026.

| Tarea | Cuándo | Qué hace |
|---|---|---|
| Consulta de comparendos | Cada cuatro horas: 0:10, 4:10, 8:10, 12:10, 16:10 y 20:10, con hasta cinco minutos de variación | Consulta en la fuente oficial, placa por placa, el estado de los comparendos de la flota y lo guarda como evidencia. Enseguida repasa las placas que la fuente no respondió, consulta el estado de cuenta de cada empresa activa por su NIT (marca como resueltos los que dejaron de aparecer) y cruza cada comparendo con los datos abiertos de multas para saber si se pagó |
| Verificación de documentos de los vehículos | Cada noche, en dos ventanas: 19:00 y 1:00 | Verifica seguro obligatorio, técnico-mecánica, propietario y departamento de matrícula. Va por tandas, empezando por los vehículos nunca verificados; reparte el turno entre las empresas activas y se detiene sola a las cinco horas y media. Lo que falte sigue en la ventana siguiente. Lo que quede «sin datos» se reintenta la noche siguiente |
| Consulta del impuesto vehicular | Cada día a las 3:30 | Consulta los vehículos particulares matriculados en los departamentos con consulta automática: primero los nunca consultados y luego los más antiguos. No repite lo consultado en los últimos siete días, salvo lo que falló, que se reintenta al día siguiente |
| Registro de ubicaciones autorizadas | Cada día a las 5:30 | Actualiza el registro público de ubicaciones autorizadas para detección por cámara y vuelve a calcular los argumentos de los derechos de petición generados y aún no enviados |
| Ronda de la sede electrónica (cambio de infractor) | Cada día a las 6:00, para cada empresa que guardó su cuenta de la sede | Trae el estado de las solicitudes en curso, prepara el lote (valida en la sede, sin radicar, los comparendos con descuento que tienen conductor), termina de radicar lo que una persona ya confirmó y quedó en cola, y completa el lugar de las infracciones. Nada se radica sin la confirmación de una persona. Si la sede rechazó la cuenta, no se reintenta hasta que la empresa la guarde de nuevo |
| Resumen diario por correo | Cada día a las 7:00 | Envía a las cuentas que lo tienen activado lo que hay por atender en cada empresa. Si no hay nada, no se envía. Se manda una sola vez por día |
| Avisos a los sistemas de las empresas | Cada cinco minutos | Entrega a las direcciones registradas en Integraciones lo ocurrido desde el último aviso |
| Copia de seguridad de la base de datos | Cada día a las 3:23 | Ver [Copias de seguridad](#4-copias-de-seguridad) |

Departamentos con consulta automática del impuesto, al 19/11/2026 (12 de 28): Antioquia, Bogotá, Bolívar, Boyacá,
Caquetá, Cesar, Córdoba, Cundinamarca, Norte de Santander, Santander, Tolima y Valle del Cauca. Santander y Caquetá se
consultan con el navegador sin pantalla que ya usa la sede (`PLAYWRIGHT_BROWSERS_PATH`); cada placa tarda unos 7
segundos. Huila está preparado sin activar. Chocó, Amazonas,
Vaupés, Vichada y San Andrés no tienen consulta en línea: el estado de cuenta se carga por archivo.

### Protecciones de las tareas

- La consulta de comparendos se detiene sola si la fuente falla tres veces seguidas.
- La verificación de documentos espera y reintenta un vehículo hasta tres veces cuando el servicio lo pide, y se
  detiene si fallan cinco vehículos seguidos.
- La consulta del impuesto se detiene si fallan cinco vehículos seguidos.
- Una tarea que no corrió porque el servidor estaba apagado corre al encenderse.
- Una dirección de avisos que falla 30 veces seguidas queda en pausa.

### Lo que no es automático

- El registro del envío de cada derecho de petición, de la respuesta de la autoridad y de las insistencias: lo hace
  una persona en la pantalla Derechos de petición.
- Los pagos que la empresa conoce por su cuenta: se registran en Pagos.
- Los conductores, los contratos y los estados de cuenta del impuesto de departamentos sin consulta en línea: se
  cargan por archivo.
- El directorio de secretarías: lo completa a mano una cuenta de la plataforma.
- La radicación del cambio de infractor: el sistema prepara el lote, pero solo radica lo que una persona confirma con
  la declaración bajo juramento. La aceptación del conductor la hace él mismo en la sede electrónica.

---

## 2. Cómo saber que la información está al día

| Dónde mirar | Qué dice |
|---|---|
| Tablero, encabezado | «Verificación al día» o «Actualizando la información», con la hora. Durante una consulta muestra «Actualizando: N de M vehículos». Si la información de pagos tiene un corte de más de una semana, lo dice al lado |
| Tablero, tarjeta «Con derecho de petición enviado» | «Todos verificados el dd/mm/aaaa, hh:mm» o cuántos faltan por verificar |
| Tablero, «Últimas verificaciones» | Los siete comparendos verificados más recientemente, con la hora |
| Flota, encabezado | «Última verificación: dd/mm/aaaa, hh:mm» |
| Flota, pestaña Vehículos | Cuántos vehículos tienen los documentos verificados y cuántos están sin datos de vencimiento |
| Impuesto vehicular, columna «Actualizado» | Fecha de la última consulta de cada placa, o «Nunca»; «No se pudo actualizar la última vez» si falló |
| Pagos, encabezado | «Información de pagos al dd/mm/aaaa» (fecha de corte de la fuente de pagos) y la última verificación |
| Puntos de fotodetección, encabezado | «Puntos autorizados al dd/mm/aaaa» |
| Cambio de infractor, panel «Sede electrónica» | El último ingreso del sistema con la cuenta de la empresa, la última preparación del lote y si la sede rechazó la cuenta |
| Usuarios, «Resumen diario por correo» | «Último envío: dd/mm/aaaa» |
| Integraciones, cada dirección | Última entrega, último error y eventos entregados |

Referencia normal: la última verificación de comparendos no debería tener más de cinco horas. La fecha de corte de
pagos depende de la publicación de la fuente y puede tener semanas (el 18/11/2026 era el 23/09/2026).

---

## 3. Qué hacer si un dato no llega

En todos los casos, antes de escalar anote la empresa, la placa o el número de comparendo, la pantalla y la hora.

### Un comparendo nuevo no aparece

1. Revise en Flota la hora de la «Última verificación». Si es de hace menos de cuatro horas, espere la siguiente
   consulta.
2. Confirme que la placa está en la flota (Flota, pestaña Vehículos, buscador). Si no está, agréguela.
3. Si la verificación tiene más de cinco horas, o la placa está y el comparendo sigue sin aparecer tras dos consultas,
   escale a soporte.

### Un comparendo del seguimiento no cambia de estado

1. Abra su ficha y revise la línea de tiempo: la última verificación y su resultado.
2. Si administra la empresa, pulse «Verificar ahora» (el rol usuario no lo ve). Si responde «Se alcanzó el tope de verificaciones» o «La verificación no se pudo
   completar», espere unos minutos; la fuente oficial puede estar lenta.
3. Si después de un día sigue igual y la fuente oficial muestra otra cosa, escale con el número del comparendo.

### Un vehículo no tiene fechas de seguro obligatorio o técnico-mecánica

1. La verificación es progresiva y corre de noche. Un vehículo recién agregado puede tardar varias noches.
2. Un vehículo «sin datos» se reintenta cada noche.
3. Si la empresa tiene las fechas, cárguelas con «Cargar vencimientos» o «Editar documentos».

### El impuesto de un vehículo no aparece

1. Revise el departamento de matrícula en Impuesto vehicular. Si dice «Sin dato», se conoce tras la verificación
   nocturna de documentos.
2. Si el departamento no tiene consulta automática, cargue el estado de cuenta por archivo.
3. Si tiene consulta automática y dice «No se pudo actualizar la última vez», pulse «Actualizar». Si vuelve a fallar,
   se reintenta al día siguiente; si falla varios días, escale.
4. «Sin impuesto a nombre de la empresa» significa que el portal no lo tiene a nombre de la empresa: puede estar a
   nombre de otra sociedad. Lo confirma la empresa, no soporte.

### El resumen diario no llegó

1. En Usuarios, confirme que la casilla de la cuenta está marcada y el «Último envío».
2. Si hoy no había nada por atender, no se envía.
3. Pulse «Enviarme una prueba». Si responde «El envío de correos no está disponible» o «No fue posible enviar el
   correo», escale.
4. Revise la carpeta de correo no deseado.

### El sistema de la empresa dejó de recibir avisos

1. En Integraciones, revise el estado de la dirección y el «Último intento».
2. Si está «En pausa por fallos seguidos», corrija con el área de sistemas de la empresa lo que dice el error, pulse
   «Probar» y luego «Reanudar». Los eventos pendientes se entregan en las vueltas siguientes.

### La plataforma no carga

1. Pruebe en otra pestaña o en otro equipo.
2. Si aparece «No fue posible conectar con la plataforma» para todos, escale como urgente.

---

## 4. Copias de seguridad

- Cada día a las 3:23 se hace una copia completa de la base de datos.
- Se conservan las copias de los últimos 14 días; las más antiguas se borran solas.
- El 18/11/2026 se comprobó que existían las copias del 16, 17 y 18/11/2026.
- Las imágenes de membrete y firma están dentro de la base de datos, así que la copia las incluye. Los PDF (derechos
  de petición, insistencias, informes, constancias) no se guardan: se arman de nuevo cada vez que se abren, con los
  datos de la base.
- Las copias se guardan en el mismo servidor de la plataforma. Si el servidor se pierde, se pierden también las
  copias. Conviene acordar una copia diaria fuera de ese servidor.
- Restaurar una copia lo hace solo soporte técnico, previa autorización del responsable del producto, porque reemplaza
  lo que se haya registrado después de la copia.

Qué se pierde y qué no ante una restauración:

| Dato | Si se restaura la copia de anoche |
|---|---|
| Comparendos, verificaciones, documentos de vehículos e impuesto | Se vuelven a traer en las siguientes consultas automáticas |
| Envíos, respuestas e insistencias registrados hoy, pagos registrados, cargas de archivos, aprobaciones, cambios de cuentas | Se pierden y hay que registrarlos de nuevo |
| Claves de integración y enlaces para clientes creados hoy | Dejan de existir; hay que crearlos de nuevo |

---

## 5. A quién escalar

| Situación | A quién | Contacto | Qué entregar |
|---|---|---|---|
| Dudas de uso, permisos, contraseñas olvidadas | Administrador de la cuenta en la empresa | [Campo a completar por el PO] | Correo de la persona |
| Una cuenta de administrador o superusuario bloqueada, una empresa nueva | Superusuario de la plataforma | [Campo a completar por el PO] | Correo, empresa y NIT |
| Datos que no llegan, errores repetidos, resumen o avisos que fallan, reporte del registro de auditoría | Soporte técnico de la plataforma | [Campo a completar por el PO] | Empresa, placa o comparendo, pantalla, hora y el mensaje exacto |
| La sede rechazó la cuenta de la empresa o un lote no se radica | Administrador de la empresa; si persiste, soporte técnico | [Campo a completar por el PO] | Empresa, mensaje del panel «Sede electrónica» y números de comparendo |
| Plataforma caída para todos | Soporte técnico de la plataforma, como urgente | [Campo a completar por el PO] | Hora de inicio y qué se ve |
| Restaurar una copia de seguridad | Responsable del producto, que autoriza, y soporte técnico, que ejecuta | [Campo a completar por el PO] | Fecha y hora hasta la que se quiere volver y por qué |
| Vehículos a nombre de otro propietario, cuentas de la empresa en portales de impuesto, liquidaciones que crean declaraciones | La empresa dueña de la flota | [Campo a completar por el PO] | Lista de placas y lo que se necesita decidir |
| Departamentos con consulta asistida pendiente (Quindío, Risaralda) | Responsable del producto | [Campo a completar por el PO] | Placas afectadas |

Los contactos no están en la documentación del proyecto: los completa el responsable del producto antes de publicar
el manual.
