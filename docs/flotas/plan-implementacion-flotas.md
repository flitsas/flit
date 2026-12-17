# Plan: nuevo producto «Flotas» en la suite FLIT

## Context
FLIT es una suite de productos separados (hub + frontend-X Next.js + core-X .NET con esquema Postgres propio). Se quiere sumar **Flotas**, que migra los módulos `/flota` y `/activos` de la rama `feature/kyverum-comparendos` (subcarpeta `kyverum-comparendos/`, app Node/tRPC/React con SQL crudo) y que **se apoye en Trámites, Diagnóstico, Impuestos y Comparendos** en vez de duplicar su información (en Kyverum todo vivía en una sola base: `cartera`, `impuestos`, etc.).

Decisiones del usuario:
- **Dueño del vehículo/placa**: Flotas (esquema `flotas` propio). Consume a los otros productos por gRPC/RabbitMQ; nunca lee sus tablas (ADR-0064).
- **Alcance**: todo, incluido PESV, conductores y contratos/recobro — entregado por **fases** (abajo).
- **Rama**: `feature/suite-flotas-jcopete-20261215`, desde `develop`.

## Paso 0 (primero al aprobar): crear la rama
`git fetch origin develop && git switch -c feature/suite-flotas-jcopete-20261215 origin/develop` (el árbol local está limpio). Primer commit: este plan en `docs/flotas/plan-implementacion-flotas.md` + ADR «Propuesto» (siguiente número tras ADR-0101: `ADR-0102-flotas-producto-propio-vehiculo-dueno.md`; solo un humano lo acepta).

## Qué hay que migrar (Kyverum)
- **Flota** (`pages/Flota.tsx`, `pages/flota/Vencimientos.tsx`; router `flota` y `vencimientos`): alta de placas por archivo/texto (lotes 4.000, tope 5.000), quitar, vista vehículos con SOAT/RTM, carga/edición de vencimientos, KPIs, exportes xlsx/PDF.
- **Activos** (`pages/Activos.tsx`, `pages/activos/*`; routers `activos`, `hojaVida`): riesgo por vehículo, indicadores de gerencia, cumplimiento por contrato, siniestros, mantenimiento, conciliación (`por_conciliar/por_aclarar/fuera`), cargas masivas (datos/siniestros/mantenimientos), ficha del vehículo con odómetro.
- **Vecinos (fases posteriores)**: `conductores`, `pesv` (24 pasos, 13 indicadores, Res. 40595/2022), `contratos`/`recobros`, tablero de tareas.
- Tablas Kyverum: `vehiculos` (+ columnas de 0009/0021/0030/0039), `siniestros`, `mantenimientos`, `lecturas_odometro`, `contratos`, `recobros`, `conductores`, `asignaciones`, `pesv_*`; auditoría `audit_log`.
- Lógica pura reusable (portar a TS en el front y a C# en el back con las mismas pruebas): `shared/{activos,vencimientos,placas,habiles,recomendacion,pesv,conductores}.ts` (~650 líneas). Hay fixtures compartidos de identificadores en `contracts/fixtures/validacion/identificadores-vehiculo.json` y `PlacaNormalizer` de Trámites: **reusar para placas**, no reescribir `shared/placas.ts`.

## Arquitectura destino (según `docs/suite/servicio-nuevo.md`)
- `services/core-flotas/` generado con `dotnet new flit-servicio -n Flotas -o core-flotas` desde `services/core-plantilla` (SDK de plataforma, outbox/inbox, `/health`, gRPC health). Esquema `flotas`, usuario `flit_flotas`. Aislamiento por tenant con filtro global EF `IEntidadDeEmpresa` + `TenantFilter` (patrón de `core-diagnostico/.../Modulos/Comun/TenantFilter.cs`, ADR-0072) y prueba de fuga por endpoint.
- `frontend-flotas/` (Next.js 16) clonando el patrón de `frontend-impuestos`/`frontend-diagnostico`: `middleware.ts` con `claimsTokenFromCookieHeader(…, "flotas")`, `app/auth`, `app/api` (BFF), `healthz`, `403`, `@flit/{ui,brand,auth,shell}`, prueba de independencia.
- Rutas front: `/flota` (+`/vencimientos`), `/activos` (+`/vehiculo/[placa]`, cargas, conciliación), luego `/conductores`, `/pesv`, `/contratos`.
- Puertos (confirmar con el líder, registrar en `docs/despliegue-y-puertos.md` §2.d): API 4038/5038/6038, web 4036/5036/6036, gRPC 8091 (siguientes libres tras IRUC).

## Cómo interactúa con los otros productos
| Necesidad de Flotas | Fuente | Mecanismo |
|---|---|---|
| Comparendos pendientes/cobro coactivo por placa (riesgo, costo 12 m, recobro) | core-comparendos | gRPC nuevo `ListarComparendosPorPlacas` (ya hay precedente `ListarMetricasPorNit`, ADR-0094) + evento de cambio |
| Impuesto vehicular por placa/vigencia | core-impuestos | gRPC (ADR-0093/0098) |
| SOAT/RTM/datos de matrícula, propietario | core-consultas (RUNT) | gRPC `consultas.proto` o bus (ADR-0065/0075) — reemplaza `documentosVehiculo.ts` y el cron `verificar-documentos.ts` |
| Dictamen/estado vehicular | core-diagnostico | gRPC/evento (ADR-0079) |
| Trámites en curso/historial de la placa | core-api (Trámites) | gRPC (ver `docs/PLACA-historial-operativo.md`) |
| Alertas/correos de vencimiento | core-notificaciones | evento por RabbitMQ |
- Contratos nuevos: `contracts/proto/flit/flotas/v1/flotas.proto`, `contracts/asyncapi/flotas-events.v1.yaml`, `contracts/openapi/flotas.v1.yaml`; los RPC que Flotas pide a otros servicios se agregan como **cambios de contrato en rama/PR propio revisado por el líder** (regla de contrato de plataforma v1.3). Mientras no existan, se usan **stubs** detrás de bandera (regla de trabajo paralelo).
- Desacoplar `situacionDe` (SQL con joins a cartera/impuestos): en Flotas se reemplaza por un **agregador de «señales»** (puerto `IFuentesDeSenales`) con un adaptador gRPC por producto y caché corta; `riesgoDelActivo` queda como función pura que recibe esas señales.

## Alta del producto en la suite (lista de archivos)
1. `services/core-flotas/**`, `frontend-flotas/**`.
2. `docker-compose.prod.yml` (bloques `core-flotas`, `frontend-flotas`, `profiles:["flotas"]`, `SVC_FLOTAS_CLIENT_SECRET`, `RABBITMQ_URL_FLOTAS`) y `.env.prod.example`.
3. `.github/workflows/cd.yml` (imágenes, puertos en `setup`, jobs `build-*`, `needs`, `case` de deploy, `deploy-gitops`), `despliegue-config.yml` + `.github/scripts/test_despliegue_flotas.py`; CI de servicios es automático.
4. `deploy/postgres/servicio-con-esquema-propio.sql` (servicio=flotas), `deploy/rabbitmq/{usuario-de-servicio.sh,definitions.json}`, `deploy/edge/nginx/flit-suite-hosts.conf.example`.
5. Gateway: ruta `/api/v1/flotas/{**catch-all}` + cluster `core-flotas-cluster` en `services/core-api/src/Flit.Gateway/appsettings.json` (+ `.example`).
6. core-api: `Flit.Modules.Security.Application/Products/ProductCodes.cs` (+`ProductCodesTests`), `Flit.Platform.Sdk/Identity/OidcDefaults.cs` (scope `platform.flotas`, cliente `svc-flotas`), `appsettings.json` (`ServiceClients`, `Suite:Hosts:ComingSoon`), DDL `NNN-flotas-producto-y-admin.sql` + migración EF (modelo: `210-iruc-producto-y-admin.sql`): producto, rol `admin_flotas`, roles de lectura/gestión.
7. Hub/UI: `frontend-hub/lib/products.ts`, `components/ui/ProductIcon.tsx`, tests; `packages/shell/src/apps.ts`, `ProductMenu.tsx`; `packages/ui` (`iconos-mapas.ts`, `ilustraciones.ts`, `Ingreso.tsx`). Reusar ilustraciones `flota.webp`, `activos.webp`, `ficha-vehiculo.webp` de Kyverum.
8. Docs: `docs/despliegue-y-puertos.md`, `docs/suite/handoff-vps-flotas.md`, modelo `docs/arquitectura/*.c4`. GitOps (`flit-gitops`, repo aparte) se hace en PR separado, no aquí.
9. Todo lo visible detrás de **bandera apagada por defecto**.

## Fases (un PR por feature hacia `develop`, commits `HU<id>: …`)
- **F0 — Esqueleto y puerta de plataforma**: plan+ADR, generar servicio y frontend, alta en core-api/gateway/hub/compose/CD, guard de suscripción (patrón `Plataforma/GuardSuscripcion.cs` de Diagnóstico), roles. Verde sin lógica de negocio.
- **F1 — Flota**: entidad `Vehiculo`, alta/baja de placas (archivo/texto), listado, vencimientos SOAT/RTM (carga, edición, estados con `AVISO_DIAS=30`, zona America/Bogota), exportes, auditoría. Verificación de documentos vía core-consultas (job con lotes/pausas/reintentos del estándar `docs/estandar-jobs-periodicos-flit.md`, ADR-0059).
- **F2 — Activos y hoja de vida**: datos del activo, estado/conciliación por lote, siniestros, mantenimientos, odómetro (no retrocede), cargas masivas, ficha del vehículo, `riesgoDelActivo` con señales de comparendos/impuestos (stubs → gRPC reales).
- **F3 — Contratos y recobro**: contratos por placa, atribución por fecha, recobros, cumplimiento por contrato, indicadores de gerencia completos.
- **F4 — Conductores y PESV**: códigos internos (sin PII; tenedor cifrado), asignaciones, nivel PESV, 24 pasos, 13 indicadores.
- **F5 — Integraciones e interacción**: RPC reales en comparendos/impuestos/diagnóstico/trámites, eventos, alertas por notificaciones, enlaces cruzados desde esos productos a la ficha de la placa.
- Pendiente a confirmar al ejecutar F2/F5: si «Qué conviene»/ficha de comparendo (argumentos, derecho de petición) se queda en Comparendos (recomendado: sí, no se migra a Flotas).

## Riesgos / puntos a validar con el líder
- Puertos y host (p. ej. `flotas.flitsas.com`), ubicación de `flit-gitops`.
- Nuevos RPC en otros servicios son contrato de plataforma: requieren revisión del líder.
- Privacidad: Kyverum no guarda personas (códigos internos); mantener esa regla (Ley 1581).
- Existen ramas `feature/AB-14933-ajustes-flota*` en remoto: revisar que no choquen.
- Kyverum usa Postgres+SQL crudo con `jsonb_to_recordset`/`LATERAL`: reescribir con EF Core + consultas por lote, con índices equivalentes.

## Verificación
- `cd services/core-flotas && dotnet test Flit.Flotas.slnx`; pruebas portadas de `activos.test.ts`, `vencimientos.test.ts`, `habiles.test.ts`, `placas.test.ts`; prueba de fuga entre tenants por endpoint.
- `cd contracts/proto && npx -y @bufbuild/buf@1.73.0 lint`.
- `pnpm --filter frontend-flotas test` y `lint`; prueba de independencia entre frontends.
- `docker build -f services/core-flotas/Dockerfile --build-context contracts=contracts/proto services` (`--platform linux/amd64` en Apple Silicon); sin configuración el contenedor debe fallar nombrando las variables.
- E2E local con compose (perfil `flotas`): login desde el hub, tarjeta del producto, 403 `PRODUCT_NOT_ENABLED` sin suscripción, alta de placas, carga de vencimientos, ficha con señales de comparendos.

## Estado de la implementación

- **F0 (2026-12-16) — hecha en la rama `feature/suite-flotas-jcopete-20261215`:** `core-flotas` (plantilla + guard de suscripción por Identidad,
  `GET /api/v1/flotas/estado`), `frontend-flotas` (shell, login por el hub, proxy, 403, inicio), producto `flotas` y rol `admin_flotas`
  (DDL 222 + migración `20261216120000_Flotas_AdminProducto`), cliente `svc-flotas`, ruta y cluster del gateway, compose, `.env.prod.example`,
  CD (`build-core-flotas`, `build-frontend-flotas`, `deploy-gitops`), validación de despliegue, nginx de ejemplo, exchange `flit.flotas`,
  tarjeta en el hub y `docs/suite/handoff-vps-flotas.md`. Todo tras bandera (`Suite:Hosts:ComingSoon`).
- **Pendiente de F0 con el líder / otros repos:** confirmar puertos; `flit-gitops` (ConfigMap, SealedSecret, app de Argo); base y usuario
  de broker por ambiente; host y certificado; modelo C4 en `docs/arquitectura`.
- Verificado: `dotnet test` de core-flotas (12/12 con Postgres), `ProductCodesTests` y `Flit.Modules.Platform.Tests`, integración de catálogo de
  productos (37/37), `frontend-flotas` (typecheck, lint, test, build), pruebas de despliegue. No se pudieron correr localmente las
  `Flit.Admin.Tests` de plataforma (requieren la base del entorno).

- **F1 (2026-12-16) — Flota, en la misma rama:** `core-flotas` con entidad `Vehiculo` y tabla de auditoría (migración `F1_Flota_Vehiculos_Auditoria`),
  filtro global por empresa y validación al guardar (ADR-0072), permisos `flotas.flota.ver|gestionar` y roles `usuario_flotas`/`admin_flotas`
  en el manifiesto (registro al arrancar), `GET /sesion`, y bajo `/api/v1/flotas/flota`: `GET /resumen`, `GET /vehiculos` (q, doc, paginación),
  `POST /vehiculos` (placas, ≤5.000), `DELETE /vehiculos/{id}`, `PUT /vehiculos/{id}/vencimientos` (fecha vacía borra) y `POST /vencimientos`
  (≤2.000 filas, `agregar`, fecha vacía no borra). Lectura de placas y estados (`AVISO_DIAS=30`, día de Bogotá) portados de Kyverum con sus pruebas.
  `frontend-flotas`: shell con dock, pantalla `/flota` (KPIs filtrables, búsqueda, tabla, alta de placas por texto/archivo, carga de
  vencimientos por CSV con reconocimiento de columnas, edición y baja).
- **Aplazado de F1:** exportes xlsx/PDF y carga desde `.xlsx` (hoy CSV/TXT); verificación automática de SOAT/RTM contra el RUNT (job sobre
  core-consultas, ADR-0059) — necesita RPC nuevos de plataforma, que revisa el líder; llega en F5. Mientras, `documentos_origen` es siempre `empresa`.
- Verificado: `dotnet test` de core-flotas 46/46 con Postgres (incluye fuga entre empresas, permisos y suscripción); `frontend-flotas`
  typecheck, lint, 7 pruebas y build.

- **F2 (2026-12-16) — Activos y hoja de vida, en la misma rama:** `core-flotas` amplía `Vehiculo` (marca, línea, VIN, entrega, valor, estado en el
  inventario con conciliación, resultado de verificación) y suma `Siniestro`, `Mantenimiento` y `LecturaOdometro` (migración
  `F2_Activos_HojaDeVida`). Permisos `flotas.activos.ver|gestionar`. Bajo `/api/v1/flotas/activos`: `resumen`, `vehiculos` (riesgo, filtros por
  nivel, estado y motivo), `vehiculos/{placa}` (ficha), `PUT vehiculos/{placa}` (datos; vacío borra), `PUT vehiculos/{placa}/estado`,
  `datos` (carga masiva; vacío no borra), `siniestros` y `mantenimientos` (alta, corrección, baja y carga por archivo sin duplicar) y `lecturas`
  (el odómetro no retrocede). `RiesgoActivo` es el port puro de `riesgoDelActivo`; las señales de comparendos e impuesto entran por el puerto
  `IFuentesDeSenales`, hoy sin adaptadores (`SinSenales`): el riesgo solo usa lo propio de Flotas hasta F5 (ADR-0064). Sin personas: conductor por
  código interno que no parece documento.
  `frontend-flotas`: `/activos` (riesgo, filtros, carga de datos), `/activos/vehiculo/[placa]` (ficha, conciliar, datos, siniestro, mantenimiento,
  kilometraje), `/activos/siniestros` y `/activos/mantenimientos` (listas y carga por CSV con lectura portada de Kyverum).
- **Aplazado de F2:** indicadores de gerencia y cumplimiento por contrato (necesitan contratos, F3); conciliación automática contra RUNT y
  señales reales de comparendos/impuesto (F5); exportes y carga `.xlsx`.
- Verificado: `dotnet test` de core-flotas 61/61 con Postgres (riesgo, ficha, conciliación, cargas, odómetro, permisos y fuga entre empresas);
  `frontend-flotas` typecheck, lint, 11 pruebas y build.

- **F3 (2026-12-16) — Contratos y recobro, en la misma rama:** `core-flotas` suma `Contrato` (placa, referencia, vigencia; sin datos del cliente) y
  `Recobro` (estado por número de comparendo) con migración `F3_Contratos_Recobro` y permisos `flotas.contratos.ver|gestionar`. Bajo
  `/api/v1/flotas/contratos`: `resumen`, lista, `carga` (actualiza por placa+referencia; avisa las placas fuera de la flota), `DELETE`, `recobro`
  (por estado), `recobro/marcar` (solo pasos permitidos y solo comparendos con contrato en su fecha) y `cumplimiento`; más
  `/activos/indicadores` (indicadores de gerencia). El riesgo del activo ya usa los contratos (vehículo sin contrato vigente → riesgo medio cuando
  la empresa usa contratos). La atribución comparendo→contrato es de Flotas; los comparendos llegan por el puerto `IFuenteDeComparendos`, hoy sin
  adaptador (`SinComparendos`): el recobro queda vacío hasta F5 (ADR-0064). `frontend-flotas`: `/contratos`, `/contratos/recobro`,
  `/contratos/cumplimiento` y los indicadores en `/activos`.
- **Decisión a validar con el líder (F5):** el contrato gRPC que Flotas pide a Comparendos (`ListarComparendosPorPlacas`: número, placa, fecha,
  valor, situación) y a Impuestos (mora/cobro por placa) es un cambio de contrato de plataforma.
- Verificado: `dotnet test` de core-flotas 69/69 con Postgres (atribución por fecha, pasos de recobro, cumplimiento, indicadores, permisos y
  fuga entre empresas, con dobles de las fuentes); `frontend-flotas` typecheck, lint, 15 pruebas y build.

- **F4 (2026-12-16) — Conductores y PESV, en la misma rama:** `core-flotas` suma `Conductor` (código interno de la empresa, categoría y vencimiento
  de la licencia) y `Asignacion` (placa, conductor, desde, hasta), más `PesvConfig`, `PesvPaso`, `PesvMeta`, `PesvActividad`, `PesvMedicion` y
  `PesvHallazgo` (migración `F4_Conductores_Pesv`), con permisos `flotas.conductores.ver|gestionar` y `flotas.pesv.ver|gestionar`. Sin personas: el
  código del conductor no puede parecer un nombre ni un documento (cinco o más cifras seguidas se rechazan, en API y en la lectura del archivo) y
  los responsables del PESV van por cargo. Bajo `/api/v1/flotas/conductores`: `resumen`, lista (por pendientes, vista por licencia), `{codigo}/comparendos`,
  `carga` (asignaciones y licencias; vacío no borra) y `DELETE` (en cascada). Bajo `/pesv`: `tablero`, `indicadores`, `infracciones`, `PUT config`,
  `PUT pasos`, metas, actividades, mediciones y hallazgos. El nivel (básico/estándar/avanzado) se calcula con la regla de la Res. 40595 de 2022;
  los indicadores 1, 2, 4, 5, 10, 11 y 13 los calcula el sistema (siniestros, kilometraje por trimestre, metas, plan y auditoría) y los demás se
  registran por periodo. La atribución comparendo→conductor es de Flotas (conductor vigente la fecha de la infracción); los comparendos llegan por
  el mismo puerto `IFuenteDeComparendos` (hoy `SinComparendos`). `frontend-flotas`: `/conductores`, `/pesv` (24 pasos y configuración),
  `/pesv/plan` (metas, plan anual, hallazgos) y `/pesv/indicadores` (incluye infracciones por código, literal k).
- **No migrado de Kyverum en F4:** el *tenedor* cifrado (tipo, número y nombre del tenedor en leasing). Es dato personal de un tercero (Ley 1581)
  y solo sirve para consultar portales de impuesto departamental, que es integración de F5; requiere decisión del líder sobre cifrado en reposo
  y documentación del Responsable. Tampoco el reporte anual en PDF del paso 20 ni el exporte `.xlsx` (aplazados con los demás exportes).
- Verificado: `dotnet test` de core-flotas 100/100 con Postgres (códigos internos, atribución por fecha, nivel PESV, indicadores calculados,
  mediciones manuales, permisos y fuga entre empresas); `frontend-flotas` typecheck, lint, 19 pruebas y build.

- **F5 (2026-12-16) — Integraciones, primera entrega, en la misma rama:**
  - **Verificación de SOAT y técnico-mecánica en el RUNT (completa, sin cambio de contrato):** `POST /api/v1/flotas/flota/verificar` (hasta 100 placas,
    permiso `flotas.flota.gestionar`) consulta `RuntIntempoService.ConsultarPorPlaca` de core-consultas y guarda solo las dos fechas (la más lejana de
    SOAT y de revisión); lo que el RUNT dice del propietario se descarta en el adaptador (Ley 1581) y los logs no llevan placas. Con `ok` actualiza sin borrar
    la fecha que el RUNT no trae y marca origen `plataforma`; `sin_datos` solo deja el resultado; ante un error no toca nada (reintentable). Apagada hasta
    que se configure `FLOTAS_CONSULTAS_ADDRESS` (responde 409 `VERIFICACION_NO_DISPONIBLE`); `svc-flotas` ya tenía el scope `platform.consultas`.
    `frontend-flotas`: botón «Verificar en el RUNT» en `/flota` (placas de la página).
  - **Comparendos por placa (contrato y servidor hechos):** servicio propio `ComparendosPlacasService.ListarComparendosPorPlacas` (aditivo; `buf lint` y
    `buf breaking` limpios; servicio aparte porque `RequireServiceToken` es por servicio y el scope es nuevo: `platform.comparendos.placas`, audiencia
    `comparendos`, solo `svc-flotas`, registrado en `OidcDefaults`, `appsettings` de core-api y la prueba de scopes de core-identity). core-comparendos lo
    atiende (`ServicioComparendosPorPlacas`: empresa de la metadata, sin desaparecidos de la fuente ni DP favorable respondido, «pendiente» = no pagado y
    activo; 1 a 500 placas). Flotas lo consume con `FuenteComparendosGrpc` (lotes de 500), apagado hasta configurar `FLOTAS_COMPARENDOS_ADDRESS`.
  - **Impuesto por placa (contrato y servidor hechos):** servicio propio `ImpuestosPlacasService.ListarSituacionPorPlacas` (scope `platform.impuestos.placas`,
    audiencia `impuestos`, solo `svc-flotas`). core-impuestos reutiliza la clasificación del listado de la flota (`ListadoPlacas`: CON_DEUDA, COACTIVO, AL_DIA…)
    para la empresa de la metadata. Flotas lo consume con `FuenteImpuestosGrpc` y `SenalesDePlataforma` suma comparendos e impuesto (mora y cobro) a las señales
    del riesgo; apagado hasta configurar `FLOTAS_IMPUESTOS_ADDRESS`. Las pruebas de servidor de core-impuestos (`SituacionPorPlacasGrpcTests`) compilan pero en
    este Mac no corren (la API de prueba no carga el certificado: `EphemeralKeySet` no soportado); deben correr en CI.
  - **Verificación nocturna (hecha):** `TrabajadorVerificacionNocturna` (BackgroundService de core-flotas, sondeo de 5 min, `Flotas__Verificacion__Trabajador=false` lo
    quita). Configuración en la fila única `flotas.verificacion_programada` (`habilitada` = false al nacer, `hora_bogota` = 2, `lote` = 50, `pausa_segundos` = 5; editable
    sin redeploy). El `UPDATE` condicionado por `ultimo_dia` es el claim entre réplicas: corre una vez al día y no gasta el día si el RUNT no está conectado.
    Recorre las empresas con flota, primero las placas nunca verificadas o con la verificación más vieja, en lotes con pausa; un fallo de una empresa no detiene
    a las demás; deja `flota.verificada_nocturna` en la auditoría (conteos, sin placas). Misma regla que la manual (`ServicioVerificacion`). Para encenderla:
    `UPDATE flotas.verificacion_programada SET habilitada = true;`.
  - **Alertas de vencimientos (hechas):** tabla `flotas.alertas_vencimientos` por empresa (hasta 5 correos de contacto, apagada por defecto) con `GET|PUT
    /api/v1/flotas/alertas` (ver: `flotas.flota.ver`; guardar: `flotas.flota.gestionar`) y la pantalla `/alertas` de `frontend-flotas`. `TrabajadorAlertasVencimientos`
    (sondeo de 5 min, desde las 7:00 de Bogotá, `Flotas__Alertas__HoraBogota`; `Flotas__Alertas__Trabajador=false` lo quita) reclama el día con un `UPDATE` condicionado y,
    en la misma transacción, deja un trabajo `notificaciones.email.send` por correo (plantilla `flotas.vencimientos.resumen`, canal `flit_smtp`) con el resumen de
    SOAT y revisiones vencidos o a 30 días o menos (hasta 30 placas, el resto contado). Sin nada que avisar marca el día y no envía. `FLOTAS_URL_FRONTEND` pone el enlace
    a `/flota`. **Para desplegar:** el usuario del broker de `svc-flotas` necesita escribir en `flit.notificaciones`
    (`deploy/rabbitmq/usuario-de-servicio.sh flotas <clave> notificaciones`, como Impuestos, gate G-8). Eventos por RabbitMQ (`flotas.vencimientos.proximos`,
    `flotas.comparendo.atribuido`): sin consumidor, se dejan para cuando alguien los pida.
  - **Enlaces cruzados (hechos en Impuestos y Comparendos):** `@flit/shell/EnlaceFlotas` muestra «Ver en Flotas» junto a la placa y lleva a `/activos/vehiculo/{placa}`. La URL sale
    de `me/apps` del usuario (host de cada ambiente: DEV `dev.flotas.flitsas.online`, QA `qa.flotas.flitsas.online`, PDN `flotas.flitsas.com` vía `Suite:Hosts` de core-api, que
    en PDN necesita el override del dominio `.com`); no se muestra si la empresa no tiene Flotas o está en «próximamente». Puesto en el detalle de la placa de Impuestos y en la
    tarjeta «Vehículo» del detalle de Comparendos. Diagnóstico y Trámites: pendientes (el detalle de Diagnóstico trata un identificador que puede ser placa o VIN; Trámites
    es de otro equipo).
  - Verificado: `dotnet test` de core-flotas 121/121; core-comparendos 16/16 en las pruebas de gRPC con Postgres (mapeo de la respuesta del RUNT y de comparendos, verificación de punta a punta, 409,
    permisos y fuga entre empresas); `ServiceTokenAudienceTests` 34/34; `frontend-flotas` typecheck, lint y 19 pruebas.
- **Pendiente de F5 (requiere al líder / otros equipos):**
  1. (Hecho) Servidor de `ListarComparendosPorPlacas` en core-comparendos.
  2. (Hecho) Impuestos: rpc por placa para `ImpuestoMora|ImpuestoCobro`; falta correr sus pruebas en CI.
  3. (Hecho, falta pantalla) Verificación nocturna: `TrabajadorVerificacionNocturna` (ADR-0059, in-process como pide el estándar; no usa flit-scheduler). Falta la
     pantalla SuperAdmin del catálogo `/admin/jobs` para editar `flotas.verificacion_programada`; hoy se enciende por SQL.
  4. (Hecho) Alertas por correo vía core-notificaciones. Eventos asyncapi: diferidos hasta que haya consumidor.
  5. (Parcial) Enlaces cruzados hechos en Impuestos y Comparendos; faltan Diagnóstico y Trámites. gRPC de Trámites/Diagnóstico hacia Flotas: sin pedir.
  6. Despliegue: variables `FLOTAS_CONSULTAS_ADDRESS`, `FLOTAS_COMPARENDOS_ADDRESS` y `FLOTAS_IMPUESTOS_ADDRESS` (gRPC de impuestos: puerto 8089), más `FLOTAS_URL_FRONTEND`, en `flit-gitops` (ConfigMap) por ambiente.
