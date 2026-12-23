# Auditoría de `cambios.pdf` frente a la rama `feature/AB-14933-ajustes-flota`

> Generado: 2026-12-10 · commit auditado `b9d1115c9` (PR #1175 / #1176) · solo lectura de código, sin pruebas ejecutadas.
> Fuente de requisitos: `docs/impuestos/cambios.pdf` (puntos 1–4 y 7–11; el PDF no trae 5 ni 6).
> Rutas: **IMP** = `services/core-impuestos/src/Flit.Impuestos.Api` · **FE** = `frontend-impuestos`.

## Resumen

| Veredicto | Cantidad |
|---|---|
| Implementado y cumple | 14 |
| Implementado y **no** cumple (parcial o distinto a lo pedido) | 22 |
| **No** implementado | 6 |
| **Total de requisitos atómicos** | 42 |

Los tres problemas de fondo:

1. **Gran parte quedó solo en el backend.** La carga asíncrona, la respuesta RUNT completa y el endpoint `/runt` existen, pero la UI no los llama.
2. **Se hizo una pantalla paralela en vez de cambiar las existentes.** Las pestañas TODAS/MASIVAS/POR PLACA (`GridLiquidaciones.tsx`) y el módulo `/reportes` no se tocaron. Lo nuevo vive en `/liquidaciones/placas`, `/gerencial` y `/alertas`.
3. **El punto 4 (contactos por departamento) se rediseñó por otro camino.** Quedó un único juego de dirección, correo y teléfono por compañía, sin departamentos. El plan de la rama lo declara como «no cubierto».

---

## 1. No implementado

| # | Requisito | Detalle |
|---|---|---|
| 4b | El contacto configurado aplica también a los impuestos liquidados desde **Diagnóstico** | Solo lo usa `ConsumidorLiquidacion` de Impuestos. core-diagnostico y core-consultas no lo leen. El plan lo excluye (`docs/impuestos/ajustes-flota-liquidacion.md:38`). |
| 4c | Al configurar, elegir **a qué departamentos aplica**; un departamento con una sola configuración | `FE/components/configuracion/PestanaContacto.tsx:12` dice literalmente «El departamento no se elige». No hay selector, validación ni restricción única en BD. |
| 4d | Agregar **más direcciones dinámicamente** | Formulario fijo de 3 campos (`PestanaContacto.tsx:64-71`). |
| 9c | Reporte de **datos faltantes** | No hay endpoint ni vista. |
| 11c | Reporte gerencial con **información global** (todas las compañías) por defecto | `FlotaEndpoints.cs:177, 211-212` abre el contexto de una sola empresa. La UI dice «Sin compañía, la tuya» (`FE/app/(app)/gerencial/page.tsx:59`). |
| 11e | Revisar la **propuesta** de `docs/impuestos/reporte-gerencial` e implementarla mejorada | No se contrastó: la carpeta está vacía en disco. El plan admite que faltan el simulador de proyección y la composición por energía. |

## 2. Implementado y cumple

| # | Requisito | Evidencia | Observación |
|---|---|---|---|
| 1d | Sin límite de placas por lote por defecto | `IMP/Persistence/Siembra/ConfiguracionPorDefecto.cs:36-38`, `CrearLiquidacionMasiva.cs:57` | Sigue aplicando el tope técnico de 40 000 filas (ver 1a). |
| 1e | Topes operativo y contractual configurables con valores grandes o vacío | `PestanaOperativa.tsx:22-31,129`, `PestanaContractual.tsx:85-96`, `ServicioConfiguracion.cs:69-80`, migración `FlotaAjustes.cs:68-75` | Se quitó el `1–5000`; el CHECK queda en `IS NULL OR >= 1`. |
| 2a | Una placa no se duplica por tenant | Índice único `ux_placas_compania_tenant_placa` (`PlacaCompaniaConfig.cs:28`) + backfill | Riesgo: dos cargas simultáneas de la misma placa → una falla con 23505 (no hay `ON CONFLICT`). |
| 2g | Cada tenant ve solo sus liquidaciones | `TenantFilter.cs:40`, `FlotaEndpoints.cs:35-38,79-80` | El filtro global ya existía; lo nuevo lo respeta. |
| 3b | MASIVAS: solo lotes, con detalle | `GridLiquidaciones.tsx:59` | **Ya existía en develop**; no cambió. |
| 7a | Reproceso masivo seleccionando placas | `POST /liquidaciones/reprocesos` (`FlotaEndpoints.cs:105-130`), checkboxes en `FE/app/(app)/liquidaciones/placas/page.tsx:67-100` | Solo en la vista nueva; no rechaza EXITOSO (ver 2d). |
| 7b | Reprocesar una placa express | Filtro `origen=express` (`FlotaEndpoints.cs:39-41`), `RelanzarItem.cs:82-111` | — |
| 8a | Alerta de reprocesos detenidos | `FlotaEndpoints.cs:159-166`, `FE/app/(app)/alertas/page.tsx` | Umbral fijo de 15 min, top 50, sin notificación. |
| 8b | Alerta de fallas de CapSolver | `solver_unavailable` / `captcha_blocked` (`FlotaEndpoints.cs:167,200-204`) | Sin ventana de tiempo: muestra fallas viejas ya resueltas. |
| 8c | Alerta de fallas de la API | `timeout`, `http_status`, `worker_lost`, `source_inactive`, `adapter_unavailable` (`FlotaEndpoints.cs:168`) | La misma salvedad que 8b. |
| 10a | Cuánto debemos | Suma de vigencias PENDIENTE (`FlotaEndpoints.cs:184`) | En `/gerencial`. |
| 10b | Qué no hemos pagado | Libro de vigencias (`FlotaEndpoints.cs:185,192-198`) | Truncado a 500 filas, sin paginación. |
| 11a | Nuevo módulo en el menú de reportes | Entradas «Gerencial» y «Alertas» (`ImpuestosShell.tsx:64-65`) | — |
| 11d | Selector por compañía | Reusa el selector global del shell (`gerencial/page.tsx:9,37,46`) | Solo para super admin. |

## 3. Implementado y no cumple

### Punto 1: lotes grandes

| # | Pedido | Qué quedó |
|---|---|---|
| 1a | Soportar más de 5 000 placas (p. ej. 35 000) | Se quitó el techo de 5 000, pero `AnalizadorCarga.cs:69` fija `MaximoFilasLeidas = 40_000`: un archivo con más filas (contando cabecera, vacías y repetidas) se rechaza. 35 000 pasa con poco margen. |
| 1b | Procesar el archivo **de forma asíncrona** | El backend tiene `POST /masiva/trabajos` (202) y un `BackgroundService` (`ProcesadorCargaMasiva.cs`), pero **la UI no lo usa**: `FE/lib/liquidaciones/api.ts:77` sigue llamando al `POST /liquidaciones/masiva` síncrono, que procesa todo dentro de la petición. No hay sondeo de estado del trabajo. |
| 1c | Guardar las placas **por tandas** | Lee en bloques de 1 000 para los `IN()`, pero escribe todo en **un solo `SaveChanges`** (`ProcesadorCargaMasiva.cs:86-98`): 35 000 ítems en una transacción, sin avance parcial. |

### Punto 2: historial por placa

| # | Pedido | Qué quedó |
|---|---|---|
| 2b | Historial con **toda** la información de cada liquidación | El endpoint devuelve un resumen: estado, capa, error, total y origen del contacto (`FlotaEndpoints.cs:81-101`). Además, **reprocesar sobrescribe el mismo ítem** (`RelanzarItem.cs:47`) en vez de agregar una ejecución nueva, así que el historial pierde ejecuciones. Tope de 100. |
| 2c | Si se carga dos veces el mismo día, solo se liquida una vez | `ReglaMismoDia` se aplica en masiva (síncrona y asíncrona) y en Diagnóstico (`MotivoYaLiquidadaHoy`). Pero solo omite si la ejecución previa de hoy fue **EXITOSA**: dos cargas seguidas antes de que termine la primera liquidan dos veces. Compara contra `ActualizadoEn` (cualquier cambio), no contra la fecha de ejecución. Diagnóstico fija UTC-5 y cuenta cualquier celda `COMPLETADO`. |
| 2d | Liquidación manual de la placa todas las veces que quiera | Express no se bloquea (ya existía). En la vista del historial, «Reprocesar selección» usa Relanzar, que **rechaza ítems EXITOSO u OMITIDA**: no hay un «liquidar ahora» por placa. |
| 2e | Ordenar DESC por **fecha de ejecución** | Ordena por `ActualizadoEn`, la última modificación (`FlotaEndpoints.cs:82`). |
| 2f | Cada ejecución en un **acordeón**, con marca de éxito o fallo | El acordeón es por **placa**; dentro hay una lista plana de enlaces (`placas/page.tsx:104-121`). La marca es texto sin badge ni color, y cualquier estado no exitoso, incluso uno **en curso**, sale como «Fallida». |

### Punto 3: pestañas, capas de error, RUNT y contrato del scraper

| # | Pedido | Qué quedó |
|---|---|---|
| 3a | TODAS: una fila **por placa** (express y lote) | La pestaña TODAS de `GridLiquidaciones.tsx` **no cambió**: sigue listando liquidaciones («Masivo, 18 placas»). La vista por placa existe aparte, en `/liquidaciones/placas`. |
| 3c | POR PLACA: solo las placas express | La pestaña filtra por tipo INDIVIDUAL, pero muestra liquidaciones, no placas. El filtro `origen=express` por placa solo existe en la vista nueva. |
| 3d | Indicar la **capa** (RUNT o Impuestos) y **cuál es el error** | La capa se guarda y se ve en el detalle del ítem (`DetalleItem.tsx:360`) y en `/placas`. Falta en el grid y en la tabla de ítems del lote. En `/placas` la fila muestra la capa **sin el error**, y el historial muestra el `errorMensaje` crudo del portal en vez del texto amigable. `AplicadorResultado.cs:191` marca IMPUESTO en cualquier no-éxito, incluido el parcial. |
| 3e | Guardar la respuesta RUNT **completa** y poder verla | Backend sí: el JSON completo se guarda cifrado y existe `GET …/items/{itemId}/runt` (`FlotaEndpoints.cs:24,152`). **La UI no lo llama**: no hay forma de verla. Si el formateo falla se guarda `null` sin rastro (`ClienteRunt.cs:144-154`). |
| 3f | Validar el contrato de errores del scraper (`scraping-plan-specs-v1`) y mostrar el error correcto | Solo se agregó `solver_unavailable` al backend, y el FE no tiene texto para él. Siguen sin clasificar `department_unsupported`, `debt_not_liquidable` y `job_not_retryable` (caen a «Depende» o al texto genérico). Ver la tabla al final. |

### Punto 4: contactos

| # | Pedido | Qué quedó |
|---|---|---|
| 4a | Dirección, correo y teléfono por compañía **y por departamento** | Un único juego por compañía (columnas `*Respaldo` en `ConfiguracionEmpresa`, `ServicioConfiguracion.cs:113-138`), que solo rellena lo que el RUNT no trae. |

### Puntos 9 y 10: reportes de flota, deuda y ahorro

| # | Pedido | Qué quedó |
|---|---|---|
| 9a | Reporte de problemas RUNT | Solo una columna «capa» en `/liquidaciones/placas`. `/reportes` no cambió. |
| 9b | Reporte de liquidaciones para flota | Último estado por placa y libro de vigencias en `/gerencial`. No hay reporte nuevo en `/reportes`. |
| 9d | Dirección aplicada | El origen de la dirección, el correo y el teléfono solo se ve dentro del historial de una placa (`FlotaEndpoints.cs:98-100`). Sin reporte agregado. |
| 9e | Estados de pago | PENDIENTE y PAZ_Y_SALVO por vigencia en `/gerencial`, con tope de 500. No existe el estado PAGADA ni un reporte en `/reportes`. |
| 9f | Historial de reprocesos | Hay historial de ejecuciones por placa, pero no distingue reprocesos y no hay reporte agregado. Además, el reproceso sobrescribe el ítem (ver 2b). |
| 10c | **Ahorro por pronto pago** (10 %, 20 %) sobre lo liquidado | Por decisión del plan (`ajustes-flota-liquidacion.md:24`) no se calcula: suma los descuentos que informó el portal, sin saber si se pagó ni si el descuento aplicó. No hay desglose 10/20 %. |
| 10d | Cruce de vigencias: pendiente y luego paz y salvo = **pagada** | La lógica existe (`FlotaEndpoints.cs:211-245`), pero (1) etiqueta PAZ_Y_SALVO, no PAGADA, y borra el total; (2) si la nueva liquidación trae deuda de **otras** vigencias, la vieja que ya no aparece queda PENDIENTE para siempre; (3) no tiene pruebas. |

### Punto 11: reportes gerenciales

| # | Pedido | Qué quedó |
|---|---|---|
| 11b | Solo administrador de compañía y Super Admin | Se protege con el permiso prestado `impuestos.configuracion.ver` (`Permisos.cs:62`). Cualquier rol con «ver configuración» entra. La ruta del FE no tiene guarda propia. |

---

## Tabla 3f: errores del scraper → clasificación → lo que ve el usuario

| Código del scraper (`scraping-plan-specs-v1/internal/adapter/adapter.go:79-103`) | Clase en core-impuestos (`ClaseError.cs`) | Texto al usuario (`FE/lib/liquidaciones/estados.ts:331-348`) |
|---|---|---|
| invalid_params, owner_validation_failed, vehicle_data_required | CorregirDatos | específico |
| portal_rejected | Depende («no inscrita» relanzable) | específico |
| captcha_blocked, auth_failed, rate_limited, timeout, http_status, proxy_failed, source_inactive, adapter_unavailable, parse_error, unexpected, worker_lost | Reintentable | específico |
| **solver_unavailable** (nuevo en la rama) | Reintentable | **genérico (falta texto en el FE)** |
| pdf_download_failed, s3_error | resultado parcial | aviso de parcial |
| **department_unsupported** | **sin clasificar → Depende** | genérico |
| **debt_not_liquidable** | **sin clasificar → Depende** | genérico |
| **job_not_retryable** | sin clasificar | genérico |

## Otros defectos vistos

- El contrato `contracts/openapi/impuestos.v1.yaml` no documenta los endpoints nuevos (`/placas`, `/reprocesos`, `/masiva/trabajos`, `/runt`, gerencial, alertas).
- No hay pruebas para `FlotaEndpoints` (libro de vigencias, alertas, reproceso masivo) ni para la carga asíncrona.
- El archivo de 20 MB se guarda como columna en `cargas_masivas` hasta que termina el trabajo.
- En `IMP/Program.cs:100-101`, `AddHostedService<ProcesadorCargaMasiva>` está indentado bajo un `if` sin llaves: se registra siempre, pero parece condicional.
- El plan `docs/impuestos/ajustes-flota-liquidacion.md` dice «se quitó el techo de 5.000», pero no menciona el tope de 40 000 filas ni que la UI sigue usando la carga síncrona.
