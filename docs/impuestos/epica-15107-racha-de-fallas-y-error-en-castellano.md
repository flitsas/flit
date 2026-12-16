# Épica 15107 — Racha de fallas del portal y error de la placa en castellano

Épica: [15107](https://dev.azure.com/FlitDevOps/FLIT%20-%20DIAGNOSTICO/_workitems/edit/15107) «[ Impuestos ] Cinco fallas seguidas avisan a soporte técnico y el error de la placa se lee sin códigos».

Estado de la épica al redactar este documento: New. Este archivo precisa el pedido con lo que ya hace cada repo y con el criterio de conteo acordado: para el correo y la novedad de cinco fallas solo cuentan los errores HTTP **5xx** y el **400**.

| Parte | Repo | Qué cambia |
|---|---|---|
| Contrato del webhook: status HTTP distinguible y frase del portal separada del texto que ve el usuario | `scraping-plan-specs-v1` | El aviso `consulta.finalizada` |
| Conteo de la racha, correo a soporte técnico, novedad en Alertas y texto visible de la placa | `2.0` (`core-impuestos` y `frontend-impuestos`) | Impuestos |

Una consulta cuenta cuando el webhook cierra la corrida. Los reintentos internos de una request (el cliente HTTP repite 429, 5xx y tiempo agotado) no suman uno cada uno.

## Situación actual

El scraper (`scraping-plan-specs-v1`, `internal/adapter/adapter.go` y `docs/03-modelo-de-datos.md`) no entrega el status HTTP como dato propio. `CheckStatus` traduce así:

- 2xx: sigue la corrida.
- 429: código `rate_limited`.
- Cualquier otro status distinto de 2xx, incluido el 400, el 401 suelto, el 403 suelto, el 404 y el 5xx: código `http_status`. El mensaje técnico es `status {n} en {url}`.
- Un login rechazado con 401 o 403 queda en `auth_failed`, no en `http_status`.

El webhook (`internal/webhook/enqueue.go`) manda `consulta.error_code`, `consulta.error_message` y `consulta.result`. En una corrida fallida:

- `result.error.message` es el texto de catálogo, sin URL ni status, salvo en `portal_rejected`, `owner_validation_failed`, `invalid_params` y `vehicle_data_required`, donde el mensaje es la frase del portal.
- `result.error.detail` es el detalle técnico y coincide con `error_message` (por ejemplo `status 500 en …`).

Impuestos (`LectorResultado`) guarda el código y, como mensaje, `result.error.message`, con respaldo en `error_message`. No guarda `result.error.detail` ni el número de status. Con eso, un 400 y un 500 llegan los dos como `http_status`.

En la flota, `mensajeAmigable` es ese `ErrorMensaje` (`ListadoPlacas`). La pantalla lo pinta antes que el catálogo en castellano de `MENSAJES_ERROR`. Si el proveedor mandó la frase del portal, esa frase es la que lee el gestor. «Ver detalle técnico» en el detalle de la placa muestra código y mensaje a quien abre la placa; no mira el rol. El detalle técnico del scraper (status y URL) no llega a esa pantalla porque Impuestos no lo persistió.

Alertas hoy agrupa fallas recientes por código, en una ventana de horas, con el texto «{n} placas con el error {codigo}». No hay racha por departamento ni correo a soporte técnico al llegar a cinco. La campana de lote terminado, la de recibos por vencer y «Liquidar ahora» ya existen.

## 1. Racha de cinco fallas por departamento

### Descripción

El conteo vive en Impuestos (`2.0`), por compañía y por departamento de la placa. Cada consulta cerrada de ese departamento se clasifica con el status HTTP que trae el webhook.

| Resultado de la consulta cerrada | Efecto en la racha |
|---|---|
| HTTP 500–599 | Suma uno |
| HTTP 400 | Suma uno. Cubre un cambio del portal: URL, modal, cuerpo que el adaptador ya no reconoce cuando el portal responde 400 |
| HTTP 401, 403, 404, 409, 422 y el resto de 4xx distintos de 400 | No suma y no reinicia. Un 401 o 403 de login (`auth_failed`) entra aquí: es acceso o permisos |
| `rate_limited` (429), `timeout`, `captcha_blocked`, `proxy_failed`, `source_inactive`, `solver_unavailable`, `unexpected`, `worker_lost` | No suma y no reinicia |
| `portal_rejected`, `owner_validation_failed`, `invalid_params`, `vehicle_data_required`, `debt_not_liquidable`, `department_unsupported` | No suma y no reinicia. La placa sí queda Fallida y se lee en Liquidaciones |
| Corrida `succeeded` o `partial` | Deja la racha de ese departamento en cero y la deja en condiciones de volver a avisar |

Una falla que no cuenta deja la racha donde estaba. Cinco 5xx con un 403 en medio siguen siendo una racha de cinco errores de portal: el 403 no la corta y no la adelanta.

Al llegar a cinco que sí cuentan, en esa misma consulta:

- Sale un solo correo a soporte técnico.
- Queda una sola novedad en Alertas.

Las consultas siguientes que vuelven a contar, mientras esa racha no se reinicie, no mandan otro correo ni abren otra novedad. Una consulta buena (`succeeded` o `partial`) de ese departamento reinicia solo ese departamento. Si después suma otras cinco, hay correo nuevo y novedad nueva.

Con cuatro o menos no hay correo ni novedad de cinco fallas. Esas placas siguen en Liquidaciones.

Dos departamentos que llegan cada uno a cinco producen dos correos y dos novedades.

El asunto del correo y el título de la novedad son «{departamento} sumó cinco fallas seguidas». El cuerpo lleva la frase clara de la falla que completó la racha y las placas de esa racha. No lleva código, status HTTP, URL ni frase del portal.

El destinatario se llama soporte técnico. Este documento no fija una dirección nueva. No se usa `CorreosAviso` de la compañía: esa lista es de la empresa. El correo sale aunque Alertas no haya cargado en el navegador.

La novedad conserva «Liquidar ahora». No reemplaza la alerta `ERROR_RECIENTE`, la de reproceso detenido ni la de recibos por vencer.

### Cambio de contrato en el scraper

Sin el status numérico, Impuestos no puede aplicar la tabla de arriba: hoy 400 y 500 son el mismo `http_status`.

En `scraping-plan-specs-v1`, el webhook de una corrida fallida que nació de una respuesta HTTP incluye `result.error.httpStatus` con el entero (400, 401, 403, 404, 429, 500, 503, …). Si la corrida no nació de un status HTTP, el campo va `null`.

Eso aplica también cuando el código semántico no es `http_status`: un login 401 o 403 (`auth_failed`) y un 429 (`rate_limited`) llevan su `httpStatus`. Un `portal_rejected` que el portal contestó con 400 lleva `httpStatus` 400, para que la racha lo cuente.

`result.error.message` sigue sin URL, sin status y sin el texto técnico. El detalle (`result.error.detail` y `error_message`) puede seguir llevando el status y la URL ya redactada, para el detalle técnico del super admin.

### Propuesta: `parse_error`

Un cambio de modal o de HTML que el portal responde en 200 no es un 400. El scraper lo cierra como `parse_error` («no fue posible leer la respuesta»). Ese caso pide la misma revisión que el 400 y, con este criterio, también suma uno a la racha. No reinicia. Si el equipo lo deja fuera, hay que tachar los criterios que lo nombran.

### Criterios de aceptación

**Contrato del webhook** (`scraping-plan-specs-v1`)

1. Dado un portal que responde 500 agotados los reintentos internos, cuando el webhook cierra la corrida, entonces `error_code` es `http_status` y `result.error.httpStatus` es 500.
2. Dado un portal que responde 400, cuando el webhook cierra la corrida, entonces `result.error.httpStatus` es 400. El código puede seguir siendo `http_status` o `portal_rejected` si el adaptador leyó un rechazo de negocio en ese 400; el status no se pierde.
3. Dado un login rechazado con 401 o 403, cuando el webhook cierra la corrida, entonces `error_code` es `auth_failed` y `result.error.httpStatus` es 401 o 403.
4. Dado un 429 agotado, cuando el webhook cierra la corrida, entonces `error_code` es `rate_limited` y `result.error.httpStatus` es 429.
5. Dado un timeout, un captcha o un fallo de proxy, sin status HTTP de cierre, cuando el webhook cierra la corrida, entonces `result.error.httpStatus` es null.
6. Dado cualquiera de esos cierres, cuando se lee `result.error.message`, entonces no contiene la URL ni el número de status. El número vive en `httpStatus` y, si hace falta, en `result.error.detail`.

**Conteo y correo** (`2.0`)

7. Dadas cinco consultas cerradas seguidas del mismo departamento con `httpStatus` 5xx, sin una consulta `succeeded` o `partial` de ese departamento en medio, cuando cierra la quinta, entonces sale un correo a soporte técnico con asunto «{departamento} sumó cinco fallas seguidas» y la frase clara del 5xx en el cuerpo, más las placas de la racha, sin código, sin status y sin frase del portal.
8. Dada una sexta consulta 5xx de esa misma racha, cuando cierra, entonces no sale otro correo y no se abre otra novedad de cinco fallas.
9. Dadas tres consultas 5xx y después una `succeeded` o `partial` del mismo departamento, cuando cierra la buena, entonces el conteo queda en cero y no hubo correo.
10. Dado el correo ya enviado y después una consulta buena de ese departamento, cuando el mismo departamento vuelve a sumar cinco que cuentan, entonces sale un correo nuevo y una novedad nueva.
11. Dadas fallas 5xx de otro departamento, cuando se mira el conteo del primero, entonces el primero no aumentó y no disparó el correo del segundo.
12. Dado un 403 o un `auth_failed` entre consultas 5xx, cuando se cuenta la racha, entonces esa consulta no suma y no deja el conteo en cero.
13. Dado un 400, cuando se cuenta la racha, entonces suma uno igual que un 5xx.
14. Dado un `parse_error`, cuando se cuenta la racha, entonces suma uno.
15. Dado un `timeout`, un `rate_limited`, un `captcha_blocked`, un `portal_rejected` sin `httpStatus` 400, o un `owner_validation_failed`, cuando se cuenta la racha, entonces no suma y no reinicia.
16. Dadas cuatro consultas que cuentan, cuando se mira Alertas y el buzón de soporte técnico, entonces no hay correo ni novedad de cinco fallas, y las placas se ven en Liquidaciones.
17. Dados Antioquia en cuatro que cuentan y Cundinamarca en cinco, cuando cierra la quinta de Cundinamarca, entonces solo Cundinamarca manda correo y novedad.
18. Dadas cinco placas distintas del mismo departamento que completan la racha, cuando sale el aviso, entonces es un correo y una novedad, y las cinco placas quedan nombradas.
19. Dadas cinco que cuentan de tipos distintos (500 y 400, o 500 y `parse_error`), cuando la quinta cierra, entonces igual es una racha. La frase clara del correo y de la novedad es la de esa quinta falla.
20. Dado que Alertas no carga en el navegador en el momento de la quinta, cuando la consulta cierra, entonces el correo sale y la novedad queda registrada.

**Alertas** (`2.0`)

21. Dada la racha en cinco, cuando el administrador abre Alertas, entonces ve una novedad titulada «{departamento} sumó cinco fallas seguidas», con la frase clara, la agrupación por departamento y las placas de la racha, sin código en el título ni en el texto.
22. Dada esa novedad, cuando se muestra la tarjeta, entonces «Liquidar ahora» sigue disponible para quien puede liquidar.
23. Dado el gestor, cuando abre Alertas, entonces ve «No tienes permiso» y «Las alertas son para el administrador de la compañía y el Super Admin.»
24. Dado que no hay alertas abiertas, cuando se abre Alertas, entonces se informa «No hay alertas abiertas» y «Cuando una placa necesite atención aparecerá aquí.»
25. Dado que Alertas está cargando, cuando se muestra la pantalla, entonces se informa «Cargando alertas…».
26. Dado que Alertas no carga, cuando se muestra el error, entonces se informa «No se pudieron cargar las alertas» y «Revisa tu conexión e intenta de nuevo.»

## 2. El error de la placa se lee en castellano

### Descripción

Quien mira la placa (gestor, administrador y super admin) lee una frase que dice qué pasó y qué hacer. No lee el código, el status, la URL ni la frase cruda del portal.

La frase clara la arma Impuestos a partir del código y, si existe, de `httpStatus`. El catálogo que ya tiene la flota (`MENSAJES_ERROR`) es la base. Estos dos textos distinguen el caso que la racha trata distinto:

| Caso | Frase clara |
|---|---|
| `httpStatus` 500–599, o código `http_status` sin número todavía | «El portal del departamento falló al responder. Puedes relanzar la placa.» |
| `httpStatus` 400, o `parse_error` | «El portal del departamento cambió y no se pudo completar la consulta. Lo revisa soporte técnico.» |
| `timeout` | «El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.» |
| `auth_failed` o 4xx distinto de 400 | «No se pudo ingresar al portal. Lo resuelve operación.» |
| `portal_rejected` que no es placa no inscrita | «El portal del departamento rechazó la consulta de esta placa.» |
| Placa no inscrita (`portal_rejected` y la frase del portal contiene «no se encuentra inscrita») | Se conserva el texto de placa no inscrita que el producto ya muestra. La frase cruda del portal no sustituye ese texto en la lista |

El resto de códigos sigue con el texto que `MENSAJES_ERROR` ya tiene (`captcha_blocked`, `rate_limited`, `proxy_failed`, `source_inactive`, `debt_not_liquidable`, `owner_validation_failed`, y los demás de `ClasificacionErrores`).

`mensajeAmigable` que devuelve la API de flota es esa frase clara. Deja de copiar `ErrorMensaje` cuando ese campo es la frase del portal o el detalle técnico.

En el scraper, la frase del portal de `portal_rejected`, `owner_validation_failed`, `invalid_params` y `vehicle_data_required` queda en `result.error.detail` (y sigue disponible como texto del portal). `result.error.message` pasa a ser la frase de catálogo, sin el texto crudo del portal. Impuestos detecta la placa no inscrita sobre el texto del portal guardado en el detalle, no sobre la frase clara.

El código, el `httpStatus` y la frase del portal se guardan para el detalle técnico. La API solo los devuelve al super admin. Gestor y administrador no los reciben: ocultarlos solo en el navegador no alcanza.

«Ver detalle técnico» lo ve el super admin. Al abrirlo aparecen el código, el status cuando existe y la frase del portal o el detalle redactado, separados de la frase clara, que sigue visible. Al cerrarlo vuelven a quedar ocultos. Gestor y administrador ven «Ver detalle técnico no está para este rol. El código y la frase del portal quedan ocultos.» El control no se ofrece como acción disponible.

### Criterios de aceptación

**Scraper** (`scraping-plan-specs-v1`)

27. Dado un `portal_rejected` con texto del portal, cuando se arma `result.error`, entonces `message` es la frase de catálogo y el texto del portal queda en `detail`, sin prefijos de excepción ni URL.
28. Dado un `http_status` 500, cuando se arma `result.error`, entonces `message` no contiene `status 500` ni la URL. El 500 está en `httpStatus`.
29. Dado un `timeout`, cuando se arma `result.error.message`, entonces el texto dice que el portal no respondió a tiempo, sin el detalle de la petición.

**Impuestos y pantalla** (`2.0`)

30. Dada una placa fallida en Liquidaciones, cuando gestor, administrador o super admin leen la columna del error, entonces ven la frase clara de la tabla de este punto, sin código, sin status y sin la frase del portal.
31. Dado el detalle de esa placa, cuando se abre, entonces se lee la misma frase clara.
32. Dado el ejemplo en que el portal agota el tiempo, cuando gestor o administrador leen la placa, entonces ven «El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.» y no ven `timeout` ni «Se agotó el tiempo de espera del portal.»
33. Dado un 500, cuando leen la placa, entonces ven «El portal del departamento falló al responder. Puedes relanzar la placa.»
34. Dado un 400 o un `parse_error`, cuando leen la placa, entonces ven «El portal del departamento cambió y no se pudo completar la consulta. Lo revisa soporte técnico.»
35. Dada una placa no inscrita, cuando leen la placa, entonces ven el aviso de placa no inscrita que el producto ya tiene, y la frase cruda del portal no aparece en la lista ni en el cuerpo del detalle.
36. Dado el super admin en el detalle de la placa, cuando abre «Ver detalle técnico», entonces ve el código, el status HTTP si existe y la frase del portal. Al cerrarlo, esos datos quedan ocultos y la frase clara sigue visible.
37. Dado el administrador o el gestor en el detalle, cuando la pantalla se muestra, entonces no hay acción «Ver detalle técnico» usable y se informa «Ver detalle técnico no está para este rol. El código y la frase del portal quedan ocultos.» La respuesta de la API no incluye código, status ni frase del portal para ese rol.
38. Dado que las placas no cargan, cuando se muestra el error, entonces se informa «No se pudieron cargar las placas» y «Revisa tu conexión e intenta de nuevo.»
39. Dado que no hay placas liquidadas, cuando se muestra el vacío, entonces se informa «Aún no hay placas liquidadas» y «Liquida una placa o sube un archivo para empezar.»
40. Dado que el detalle de la placa no carga, cuando se muestra el error, entonces se informa «No se pudo cargar la placa» y «Revisa tu conexión e intenta de nuevo.»
41. Dada una placa sin ejecuciones, cuando se abre, entonces se informa «Esta placa aún no tiene ejecuciones» y «Cuando se liquide, cada ejecución aparecerá aquí.»
42. Dado que la lista o la placa están cargando, cuando se muestra el estado, entonces se informa «Cargando placas…» o «Cargando la placa…».

## 3. Permisos, campana y Backoffice

### Descripción

Este punto no abre ni cierra pantallas nuevas, salvo el detalle técnico del punto 2. La matriz que ya tiene Impuestos se mantiene.

| Rol | Qué hace |
|---|---|
| Super admin | Entra a Impuestos, Reportes, Backoffice, Usuarios y Configuración. Abre Alertas desde la campana. Entra a Liquidaciones y al detalle de la placa. Abre el detalle técnico |
| Administrador de la compañía | Entra a Impuestos, Reportes, Usuarios y Configuración. Abre Alertas desde la campana. Entra a Liquidaciones y al detalle de la placa. No ve Backoffice. No abre el detalle técnico |
| Gestor | Entra a Impuestos y a Reportes. Entra a Liquidaciones y al detalle de la placa. No abre Alertas. No ve Backoffice, Usuarios ni Configuración. No abre el detalle técnico |
| Soporte técnico | Recibe el correo de la racha. Este pedido no le abre ni le cierra una pantalla de Impuestos |

Quien no tiene Liquidaciones y entra a esa pantalla, o al detalle de la placa, ve «Esta pantalla no está para este rol» y «Liquidaciones sigue para el gestor y el administrador.»

Backoffice sigue solo para el super admin: estado, credenciales, contrato e historial. Alertas sigue para el administrador de la compañía y el super admin. Liquidaciones sigue para el gestor, el administrador y el super admin.

La campana sigue avisando «Lote terminado» con «Ya está el resultado de cada placa del lote.» y «Recibos por vencer» con «Hay placas con el recibo por vencer.» Quien ve Alertas sigue viendo en la campana el enlace a la alerta abierta, incluida la novedad de cinco fallas. Quien no ve Alertas no ve ese enlace.

### Criterios de aceptación

43. Dado el super admin, cuando abre el menú, entonces ve Impuestos, Reportes, Backoffice, Usuarios y Configuración, y entra a Backoffice con estado, credenciales, contrato e historial.
44. Dado el administrador, cuando abre el menú, entonces no ve Backoffice y sí entra a Liquidaciones, al detalle de la placa y a Alertas.
45. Dado el gestor, cuando abre el menú, entonces ve Impuestos y Reportes, entra a Liquidaciones y al detalle de la placa, y no ve Backoffice, Usuarios ni Configuración.
46. Dado un rol sin Liquidaciones, cuando entra a Liquidaciones o al detalle de la placa, entonces ve «Esta pantalla no está para este rol» y «Liquidaciones sigue para el gestor y el administrador.»
47. Dada la campana con datos, cuando se abre, entonces siguen «Lote terminado» y «Recibos por vencer» con sus textos de hoy, también si existe la novedad de cinco fallas.
48. Dado quien ve Alertas y hay una alerta abierta, cuando mira la campana, entonces ve el aviso de alerta abierta y puede abrir Alertas desde ahí.
49. Dado que los avisos no cargan, cuando se muestra la campana, entonces se informa «No se pudieron cargar los avisos» y «El resto de Impuestos sigue funcionando.»
50. Dado que no hay avisos, cuando se muestra la campana, entonces se informa «No tienes avisos». Mientras carga se informa «Cargando avisos…».
51. Dado «Liquidar ahora» en la novedad de cinco fallas, cuando el administrador o el super admin lo usa, entonces el reproceso de esas placas se comporta como en el resto de Alertas.

## Fuera de este documento

- No se inventa una dirección de correo. Si Impuestos todavía no tiene un destinatario de soporte técnico distinto de `CorreosAviso`, hay que confirmarlo con el líder técnico antes de enviar el primer correo.
- No se cambia la clase de error (`REINTENTABLE`, `DEPENDE`, `OPERACION`) ni quién puede relanzar una placa. Un 400 que suma a la racha puede seguir en la clase que ya tiene el código (`http_status` es reintentable; `parse_error` es de operación).
- La alerta `ERROR_RECIENTE` por código, dentro de la ventana de horas, sigue existiendo. La novedad de cinco fallas es otra.
- No se escribe implementación en este archivo.
