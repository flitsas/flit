# Manual de administración

Seguimiento de comparendos. Versión del 18/11/2026.

Para administradores de cada empresa y superusuarios de la plataforma. Las convenciones están en el
[índice](README.md).

## Contenido

1. [Cuentas y roles](#1-cuentas-y-roles)
2. [Usuarios](#2-usuarios)
3. [Resumen diario por correo](#3-resumen-diario-por-correo)
4. [Contraseña temporal y cambio de clave](#4-contraseña-temporal-y-cambio-de-clave)
5. [Integraciones](#5-integraciones)
6. [Empresas](#6-empresas)
7. [Datos personales de conductores y tenedores](#7-datos-personales-de-conductores-y-tenedores)
8. [Registro de auditoría](#8-registro-de-auditoría)

---

## 1. Cuentas y roles

### Los tres roles

| Rol | Qué hace | Qué cuentas administra |
|---|---|---|
| Superusuario | Todo. Puede aprobar documentos y pagos que él mismo generó o pidió. | Cuentas de cualquier rol |
| Administrador | Consulta y gestiona: genera y envía derechos de petición, carga archivos, registra pagos, aprueba lo que generó o pidió otra persona, cambia la plantilla y las integraciones. | Solo cuentas de rol usuario |
| Usuario | Solo consulta y descarga. Puede pedir el pago de un comparendo. No ve «Verificar ahora». | Ninguna |

### Cuenta de empresa o de la plataforma

- **Cuenta de empresa**: pertenece a una empresa. Ve y trabaja solo sobre esa empresa, pida lo que pida. Si la
  empresa se desactiva, la cuenta no puede entrar.
- **Cuenta de la plataforma**: no pertenece a ninguna empresa. En la barra superior elige qué empresa ver; si no
  elige, ve la primera empresa activa. Cada pestaña del navegador conserva su propia empresa elegida: cambiarla en una
  pestaña no cambia las demás, y una pestaña nueva arranca con la última elegida. Si además es superusuario o
  administrador, puede crear y desactivar empresas y editar el directorio de secretarías, que es común a todas.

El superusuario siempre es de la plataforma: no puede pertenecer a una empresa.

### Reglas que aplica la plataforma

- No hay registro público: las cuentas las crea un administrador o un superusuario.
- Una cuenta de empresa solo ve y administra cuentas de su misma empresa.
- Nadie puede cambiar su propio rol ni desactivar su propia cuenta. Cada quien puede corregir su nombre.
- Un cambio de rol o de estado cierra las sesiones abiertas de esa cuenta.
- La sesión dura 12 horas.

---

## 2. Usuarios

Se abre desde el menú de la cuenta, «Usuarios». Solo lo ven administradores y superusuarios.

La lista muestra nombre, correo, rol, estado («Activa» o «Inactiva», y «Con contraseña temporal» si aún no la cambió) y
último ingreso. Los filtros «Todos», «Activos» e «Inactivos» y el buscador por nombre o correo ayudan a ubicar una
cuenta. En las cuentas que su rol no puede administrar aparece «Solo un superusuario la administra».

Desde la pantalla Empresas, la cifra «Cuentas propias» de una empresa abre esta lista filtrada por esa empresa.

### Paso a paso: crear una cuenta

1. Pulse «Crear usuario».
2. Escriba el nombre completo y el correo electrónico.
3. Elija el rol. Solo aparecen los roles que usted puede asignar.
4. Si su cuenta es de la plataforma y el rol no es superusuario, elija la empresa, o «Plataforma (ve todas las
   empresas)».
5. Pulse «Crear usuario».
6. La plataforma muestra la **contraseña temporal** una sola vez. Pulse «Copiar» y entréguela a la persona por un
   canal seguro, separado del correo de acceso.
7. Pulse «Listo». La persona deberá cambiarla en su primer ingreso.

### Paso a paso: editar una cuenta

1. Pulse «Editar» en la fila.
2. Corrija el nombre o cambie el rol.
3. Pulse «Guardar». Si cambió el rol, la persona debe volver a ingresar.

El correo no se puede cambiar. Si una persona cambia de correo, cree una cuenta nueva y desactive la anterior.

### Paso a paso: restablecer la contraseña de otra persona

1. Pulse «Restablecer contraseña» en la fila.
2. Confirme. La contraseña actual deja de servir y sus sesiones se cierran.
3. Copie la contraseña temporal nueva y entréguela a la persona.

Su propia contraseña no se restablece aquí: se cambia desde «Cambiar contraseña».

### Paso a paso: desactivar o activar una cuenta

1. Pulse «Desactivar» (o «Activar») en la fila.
2. Confirme. Una cuenta desactivada no puede ingresar y sus sesiones abiertas se cierran. Se puede activar de nuevo
   cuando se quiera; vuelve a entrar con su contraseña.

Las cuentas no se borran: se desactivan, para conservar el registro de lo que hicieron.

### Mensajes que puede ver

| Mensaje | Qué hacer |
|---|---|
| «Ya existe una cuenta con ese correo.» | Busque la cuenta existente; si está inactiva, actívela. |
| «Tu cuenta no puede crear cuentas con ese rol.» | Un administrador solo crea cuentas de rol usuario. |
| «El superusuario es de la plataforma y no pertenece a una empresa.» | Elija «Plataforma» como empresa. |
| «No puedes cambiar tu propio rol ni desactivar tu propia cuenta.» | Pídalo a otro superusuario. |
| «Tu cuenta no puede administrar una cuenta con ese rol.» | Pídalo a un superusuario. |
| «Escribe un correo válido.» / «Escribe el nombre completo.» | Corrija el dato. |

---

## 3. Resumen diario por correo

Al final de la pantalla Usuarios está la sección «Resumen diario por correo».

- Cada mañana, a las 7:00, quien lo tenga activado recibe lo que hay por atender en su empresa: peticiones vencidas o
  por vencer, documentos por enviar, comparendos nuevos y casos para reclamar. Son las mismas tareas de «Para hoy»
  del Tablero.
- Si no hay nada pendiente, no se envía.
- Las cuentas de la plataforma lo reciben de todas las empresas activas.

### Paso a paso

1. Marque o desmarque la casilla de la cuenta. El cambio se guarda al momento. Cada quien cambia la suya; la de otra
   cuenta la cambia quien puede administrarla (el administrador, solo las de rol usuario de su empresa).
2. Para ver cómo llega, pulse «Enviarme una prueba». Llega a su correo el resumen de la empresa que está viendo.

Si el envío de correos no está configurado, la lista se ve deshabilitada y dice por qué.

**[Pendiente de validar por QA]** Marcar o desmarcar la casilla no se ejecutó en las pruebas.

| Mensaje | Qué hacer |
|---|---|
| «Hoy no hay nada por atender en esta empresa, así que no habría resumen.» | Normal; no hay resumen que enviar. |
| «El envío de correos no está disponible en este momento.» | Avise a soporte. |
| «No fue posible enviar el correo.» | Inténtelo más tarde; si se repite, avise a soporte. |

---

## 4. Contraseña temporal y cambio de clave

### Reglas de la contraseña

- Mínimo 10 caracteres, sin contar espacios al inicio o al final, y máximo 128.
- Al menos una letra y un número.
- La nueva debe ser distinta de la actual.

### Primer ingreso con contraseña temporal

1. Ingrese con el correo y la contraseña temporal.
2. La plataforma muestra «Define tu contraseña». Mientras no la cambie, no puede usar nada más.
3. Escriba la contraseña temporal, la nueva y repítala.
4. Pulse «Guardar contraseña». Si no quiere seguir, «Salir».

### Cambiar la contraseña propia

1. Menú de la cuenta, «Cambiar contraseña».
2. Escriba la actual, la nueva y repítala.
3. Pulse «Guardar contraseña». Las demás sesiones abiertas de su cuenta se cierran; esta sigue activa.

### Cerrar sesión en todos los equipos

«Salir» cierra solo el navegador donde está. Si dejó la cuenta abierta en otro equipo, en «Cambiar contraseña» pulse
«Cerrar sesión en todos los dispositivos».

### Si olvidó la contraseña

No hay recuperación por correo. Pida a un administrador que la restablezca (vea [Usuarios](#2-usuarios)).

### Protección contra intentos

Tras varios intentos fallidos desde el mismo equipo o para el mismo correo, la plataforma responde «Demasiados
intentos. Espera unos minutos e inténtalo de nuevo.». También limita los cambios de contraseña seguidos.

| Mensaje | Qué hacer |
|---|---|
| «Correo o contraseña incorrectos.» | Revise los datos. También aparece si la cuenta está desactivada o su empresa está inactiva. |
| «La contraseña actual no coincide.» | Escriba la actual (o la temporal) correctamente. |
| «Las dos contraseñas nuevas no coinciden.» | Escriba la misma en los dos campos. |
| «Cambia tu contraseña temporal para continuar.» | Complete el cambio de contraseña. |

---

## 5. Integraciones

Se abre desde el menú de la cuenta, «Integraciones». Solo para administradores y superusuarios. Permite que el
sistema propio de la empresa (de cartera o de flota) consulte la plataforma o reciba avisos, sin que nadie entre a la
pantalla. Está pensada para el área de sistemas de la empresa.

### Claves

Una clave identifica al sistema de la empresa. Cada empresa puede tener hasta 10 claves activas.

**Paso a paso: crear una clave**

1. Pulse «Crear una clave».
2. Escriba un nombre que diga dónde se usará (por ejemplo «Sistema de cartera»).
3. Si el sistema también debe agregar vehículos a la flota, marque «Permitir que también cargue vehículos a la flota».
4. Pulse «Crear la clave».
5. Copie la clave en ese momento y pulse «Ya la guardé». La plataforma no la vuelve a mostrar; quien la tenga puede
   consultar los datos de la empresa.

**Paso a paso: revocar una clave**

1. Pulse «Revocar» en la clave y confirme. El sistema que la use deja de funcionar al momento.

La lista muestra cómo empieza cada clave, quién la creó, si es solo de consulta y su último uso.

### Lo que el sistema de la empresa puede consultar

La guía de la pantalla lo detalla. En resumen:

| Consulta | Qué entrega |
|---|---|
| Comparendos | Comparendos de la empresa, filtrables por estado (pendientes, resueltos o todos), placa y fecha desde la que se detectaron |
| Vehículos | Vehículos de la flota con sus pendientes y la última verificación |
| Agregar vehículos | Hasta 5.000 placas por llamada; exige una clave con permiso de carga |
| Derechos de petición | Generados y enviados, con su respuesta |

Las respuestas vienen de a 100 registros por página y cada clave admite hasta 120 consultas por minuto.

### Avisos

La plataforma puede avisar al sistema de la empresa, cada pocos minutos (la tarea corre cada cinco), lo que ocurrió
desde el último aviso: un
comparendo nuevo, un comparendo que dejó de estar pendiente (dice si quedó pagado), un derecho de petición enviado y
una respuesta registrada. Cada empresa puede registrar hasta 5 direcciones.

**Paso a paso: registrar una dirección de avisos**

1. Pulse «Registrar avisos».
2. Escriba la dirección del sistema. Debe empezar por https://, usar un nombre de dominio y ser accesible desde
   internet.
3. Pulse «Registrar».
4. Copie el **secreto** que aparece una sola vez: con él, el sistema comprueba que cada aviso viene de la plataforma
   (la guía explica cómo).
5. Pulse «Probar» para enviar un aviso de prueba. **[Pendiente de validar por QA]** Necesita un sistema externo que
   reciba el aviso; no se ejecutó en las pruebas.

En cada dirección: «Probar», «Pausar» o «Reanudar» y «Quitar» (pide confirmación). Pausar y reanudar quedan en el
registro de auditoría. Si el sistema no responde, la plataforma reintenta en la
vuelta siguiente; tras 30 fallos seguidos la dirección queda «En pausa por fallos seguidos» y hay que reanudarla.

| Mensaje | Qué hacer |
|---|---|
| «La empresa ya tiene 10 claves activas. Revoca una para crear otra.» | Revoque una que no se use. |
| «La dirección debe empezar por https:// y usar el puerto normal.» | Corrija la dirección. |
| «La dirección debe usar un nombre de dominio, no un número.» | Use el nombre del servidor. |
| «La dirección no apunta a un servidor público.» | El área de sistemas debe publicarla en internet. |
| «Esa dirección ya está registrada.» | Ya existe; use «Probar». |
| «El aviso de prueba no llegó: [detalle]» | Revise con el área de sistemas el detalle que muestra el mensaje. |

---

## 6. Empresas

Se abre desde el menú de la cuenta, «Empresas». Solo para cuentas de la plataforma que administran.

Cada tarjeta muestra el nombre, el NIT, si está inactiva o si es la que está viendo, y cuatro cifras que llevan a la
pantalla correspondiente: Vehículos, Pendientes, Con derecho de petición enviado y Cuentas propias. «Cuentas propias»
cuenta solo las cuentas creadas para esa empresa; las cuentas de la plataforma también la ven y no se cuentan ahí.

### Paso a paso: crear una empresa

1. Pulse «Crear empresa».
2. Escriba el NIT (solo números, sin dígito de verificación) y el nombre o razón social.
3. Pulse «Crear empresa». Cada empresa tiene su propia flota, sus comparendos y sus usuarios, separados de las demás.
4. Cree después sus cuentas desde Usuarios y agregue sus vehículos desde Flota.

### Paso a paso: abrir una empresa

1. Pulse «Abrir tablero» o una de sus cifras. La empresa queda elegida en la barra superior. Una empresa inactiva no
   ofrece abrir su tablero.

### Paso a paso: desactivar o activar una empresa

1. Pulse «Desactivar» y confirme. Sus cuentas dejan de entrar y su flota deja de verificarse.
2. Para reactivarla, pulse «Activar».

| Mensaje | Qué hacer |
|---|---|
| «Ya existe una empresa con ese NIT.» | Busque la existente; si está inactiva, actívela. |
| «Solo la plataforma administra empresas.» | Su cuenta es de empresa. |

---

## 7. Datos personales de conductores y tenedores

La autorización del banco para guardar datos de tenedores y de conductores (Ley 1581 de 2012) quedó confirmada el
18/11/2026. Con ella:

- Los datos del tenedor de un vehículo (tipo y número de documento y nombre) se guardan cifrados desde Conductores,
  solo para conocer el impuesto que se factura a su nombre.
- El conductor de cada placa para el cambio de infractor (tipo y número de documento y, si se da, nombre) se guarda
  cifrado, por archivo o escrito a mano, y se recuerda para los próximos comparendos de esa placa.
- La cuenta de la empresa en la sede electrónica se guarda cifrada para que el sistema radique el cambio de infractor.
  La guarda o la quita un administrador desde la pantalla Cambio de infractor.
- Las cartas de cambio de infractor se guardan cifradas con el trámite y solo las abren los administradores.
- Cada consulta y cada cambio de estos datos queda en el registro de auditoría.

Fuera de esto, la plataforma sigue sin guardar nombres ni documentos de conductores en Conductores: allí se identifican
con el código interno de la empresa.

## 8. Registro de auditoría

La plataforma deja constancia de quién hizo qué y cuándo. Queda registrado, entre otros:

- cada ingreso, cada intento fallido y cada salida (también «salir de todos los dispositivos»);
- cada cambio de contraseña y cada restablecimiento;
- la creación de cuentas y cada cambio de nombre, rol o estado, con el valor anterior y el nuevo;
- la regla de aprobación, cada aprobación de documentos y cada solicitud y decisión de pago;
- la generación, el envío, la anulación, la respuesta y la insistencia de cada derecho de petición, y los cambios en
  los datos del peticionario y en el pie de página de la plantilla;
- lo que se agrega o se quita de la flota, las cargas de vencimientos, conductores, contratos, impuestos y pagos, y
  cada cambio de estado del recobro y del cambio de infractor;
- cada consulta, cambio o retiro de los datos del tenedor de un vehículo, y cada conductor por placa guardado o cargado
  para el cambio de infractor;
- la creación y desactivación de empresas y cada cambio en el directorio de secretarías;
- los cambios del resumen diario;
- la creación y revocación de claves, direcciones de avisos y enlaces para clientes;
- la cuenta de la empresa en la sede electrónica (guardada o quitada), cada preparación del lote, el lote confirmado a
  nombre de quien lo confirmó, cada radicación, y la generación y cada apertura de las cartas de cambio de infractor.

Además, las aprobaciones y decisiones de pago muestran en pantalla quién las tomó y cuándo, y los documentos
muestran quién los generó.

No hay una pantalla para consultar este registro. Si necesita un reporte (por ejemplo, para una auditoría interna o
para aclarar un cambio), pídalo a soporte indicando la cuenta, el periodo y la acción. Vea el
[manual de operación](operacion.md#5-a-quién-escalar).
