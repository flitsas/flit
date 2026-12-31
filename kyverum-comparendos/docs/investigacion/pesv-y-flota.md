# PESV y gestión de flota: de seguimiento de comparendos a control de la flota

Investigación para el PO. Corte: 18/11/2026. Base de código leída: `origin/main` en `bea6a85` (rama
`investigacion/pesv-flota`). Todas las fuentes se consultaron el 18/11/2026, salvo donde se indica otra fecha.

Convención de este documento:

- **[V]** verificado en la fuente citada (texto leído en esta pasada).
- **[I]** inferido: razonamiento propio a partir de lo verificado. Debe confirmarlo el abogado del banco o el PO.
- **[D]** desconocido: no se pudo establecer con las fuentes disponibles.

## 1. Resumen ejecutivo

1. **La flota de 4.600 vehículos en leasing o renting probablemente no es el PESV del banco.** La metodología vigente
   cuenta como flota los vehículos "puestos al servicio de la organización para el cumplimiento de sus funciones"
   (Res. 40595 de 2022, anexo, Capítulo I, tamaño de la organización) [V]. Un carro entregado en leasing a un cliente
   está al servicio del cliente, no del banco. El obligado a tener PESV sobre esos vehículos es, en principio, el
   locatario que los usa para su operación (si supera 10 vehículos o contrata o administra conductores) [I]. El banco
   tiene su propio PESV por sus empleados y vehículos de operación, que es otra cosa [I].
2. **Lo que el banco necesita del sistema es control del activo y de sus riesgos como propietario**, y eso el sistema
   ya lo hace mejor que el mercado en comparendos, cámaras, impuestos, SOAT y revisión técnico-mecánica, recobro al
   locatario y portal del locatario. Lo que falta para "gestión efectiva de flota" es: estado y ciclo de vida de cada
   activo (contrato, kilometraje, siniestros, mantenimiento declarado por el locatario o el taller), costo por
   vehículo y por contrato, y un tablero de riesgo por locatario.
3. **El PESV sí da valor, pero como servicio que el banco ofrece a sus locatarios empresariales.** Varios pasos del
   PESV del locatario dependen de información que tiene el dueño del vehículo: hoja de vida y mantenimiento (paso 17),
   historiales que deben entregar contratistas y terceros (paso 18) y el número de infracciones por código que se
   reporta cada año (paso 20, literal k) [V]. El sistema ya produce la parte de infracciones. Extender el portal del
   locatario con la "carpeta PESV del vehículo" convierte al banco en proveedor de evidencia para el PESV de sus
   clientes, sin tratar datos de conductores.
4. **El reporte anual cambió de canal para empresas que no son de transporte.** El banco y sus locatarios no
   transportadores (misionalidad 2) reportan al Ministerio del Trabajo por un formulario, a más tardar el 31 de enero de
   cada año; el reporte de 2025 tuvo plazo hasta el 30 de mayo de 2026 y desde 2027 todo reporte posterior al 31 de
   enero es extemporáneo, con las sanciones del artículo 13 de la Ley 1562 de 2012 (Circular 034 de 2026 del
   Ministerio del Trabajo) [V]. Las empresas de transporte vigiladas por la Supertransporte reportan en el módulo PESV
   de VIGIA 2 (Res. 1455 de 2025 de la Supertransporte) [V].
5. **El mayor riesgo de evolucionar es el de datos personales.** Licencias, exámenes, capacitación, siniestros con
   lesionados y telemetría de un conductor que no es empleado del banco son datos personales de un tercero (y los de
   salud son sensibles, art. 5 Ley 1581) [V]. Hoy el sistema evita guardarlos salvo la excepción cifrada del tenedor.
   La propuesta mantiene esa regla: el sistema trabaja por vehículo y por contrato, y lo que es del conductor lo
   gestiona el locatario en su propio PESV, o entra solo con autorización documentada y cifrado.

Prioridad propuesta (detalle en la sección 8): primero lo que reduce pérdida y riesgo del banco como propietario
(ficha del activo, siniestros declarados, cumplimiento contractual del locatario, costo por contrato); después la
carpeta PESV del vehículo para el locatario; al final, y solo si el banco lo pide para su propio PESV, el módulo PESV
completo de 24 pasos.

## 2. Alcance y método

- Norma: textos en normogramas oficiales (Cancillería, Secretaría del Senado, Alcaldía de Bogotá) y en el sitio de la
  Superintendencia de Transporte. No se cita de memoria: cuando un texto no se pudo leer, se marca [D].
- Mercado: solo páginas públicas (funciones, módulos y precios publicados). Sin cuentas, sin saltar autenticación y
  sin copiar código. En MiPESV se revisó la página pública (sección 13).
- Código: lectura de `client/src/pages`, `server/`, `shared/`, `migrations/` y `docs/BACKLOG.md`.
- Límites de esta pasada: el servicio de extracción web agotó su cupo diario durante la investigación; la página de la
  Ley 1562 de 2012 en la Secretaría del Senado rechazó la conexión, por lo que el monto de sus multas queda [D].

## 3. Marco normativo vigente

### 3.1 Normas del PESV

| Norma | Artículo | Qué exige | Vigencia | Fuente |
|---|---|---|---|---|
| Ley 1503 de 2011 (D.O. 48.298, 30/12/2011) | Art. 12, modificado por el art. 110 del Decreto Ley 2106 de 2019 | Toda entidad pública o privada con flota de más de 10 vehículos automotores o no automotores, o que contrate o administre conductores, debe diseñar e implementar un PESV según su misionalidad y tamaño, con la metodología de MinTransporte, articulado con el SG-SST. No requiere aval. Contenido mínimo: diagnóstico de riesgos, capacitación, compromiso directivo, inspección y mantenimiento periódico (incluye vehículos de trabajadores puestos al servicio de la organización) [V] | Vigente, con la modificación indicada | http://www.secretariasenado.gov.co/senado/basedoc/ley_1503_2011.html |
| Ley 1503 de 2011 | Art. 12A, adicionado por el art. 2 de la Ley 2050 de 2020 | Programa pedagógico del Gobierno sobre PESV [V] | Vigente | Misma fuente |
| Ley 2050 de 2020 (D.O. 51.404, 12/08/2020) | Art. 1 | La verificación del PESV corresponde a la Supertransporte, los organismos de tránsito o el Ministerio del Trabajo, cada uno en su competencia [V] | Vigente | http://www.secretariasenado.gov.co/senado/basedoc/ley_2050_2020.html |
| Ley 2050 de 2020 | Art. 3 | La ANSV debe tener una herramienta informática para que las autoridades reporten la verificación [V] | Vigente | Misma fuente |
| Ley 2050 de 2020 | Art. 6 | Quien no diseñe e implemente debidamente el PESV se sanciona por la Ley 336 de 1996 o por el art. 13 de la Ley 1562 de 2012, según su misionalidad [V] | Vigente | Misma fuente |
| Ley 2050 de 2020 | Art. 7 | Las entidades estatales que contraten con obligados deben exigir como obligación contractual acreditar el PESV [V] | Vigente | Misma fuente |
| Decreto 1079 de 2015 | Art. 2.3.2.3.2, modificado por el Decreto 1252 de 2021 | Obligación de diseñar e implementar el PESV con la metodología; reparto de la verificación en el sector transporte (Supertransporte para radio nacional; organismos de tránsito para radio municipal, distrital o metropolitano) [V, citado dentro de la Res. 40595] | Vigente | Texto transcrito en la Res. 40595 (fila siguiente) |
| Resolución 20223040040595 de 2022 de MinTransporte (12/07/2022; D.O. 52.102 del 21/07/2022) | Arts. 1 a 5 y anexo | Adopta la metodología de diseño, implementación y verificación; 24 pasos en 4 fases PHVA; tres niveles por misionalidad y tamaño; 13 indicadores mínimos; reporte anual de autogestión. Art. 3: obligados nuevos tienen 1 año desde su constitución. Art. 4: quienes tenían PESV registrado debían actualizarlo en 1 año. Art. 5: rige desde su publicación y deroga la Res. 1565 de 2014 [V] | Vigente; no se encontró norma que la modifique o derogue | https://www.cancilleria.gov.co/sites/default/files/Normograma/docs/resolucion_mintransporte_40595_2022.htm (copia servida el 17/11/2026) |
| Circular 034 de 2026 del Ministerio del Trabajo (30/03/2026) | Única | Procedimiento del reporte de autogestión para misionalidad 2 (empresas cuya actividad no es el transporte): formulario en línea, plazos por último dígito del NIT; el reporte de 2025 vence el 30/05/2026; desde entonces todo reporte posterior al 31 de enero es extemporáneo y se sanciona por el art. 13 de la Ley 1562 de 2012 [V] | Vigente | https://www.alcaldiabogota.gov.co/sisjur/normas/Norma1.jsp?i=192890&dt=S |
| Resolución 1455 de 2025 de la Supertransporte (26/02/2025) | Modifica la Circular Única de Infraestructura y Transporte | Traslada el reporte PESV de sus vigilados al módulo PESV de SINST VIGIA 2; las variables mensuales, trimestrales y anuales se reportan a más tardar el décimo día hábil del mes siguiente al periodo [V] | Vigente | https://www.supertransporte.gov.co/documentos/2025/febrero/OTIC_27/Resolucion-1455-de-2025.pdf y anexo técnico https://www.supertransporte.gov.co/documentos/2025/febrero/OTIC_27/Anexo-Tecnico-PESV.pdf |
| Resolución 14305 de 2024 de la Supertransporte | Adopta SINST VIGIA 2 | Plataforma de reporte de los vigilados [V, por referencia de la Res. 1455] | Vigente | https://www.supertransporte.gov.co/documentos/2025/enero/DelegaturaPU_10/2/14305.pdf |

Búsqueda de normas posteriores a 2022 que modifiquen la metodología: no se encontró ninguna resolución de MinTransporte
que modifique o derogue la Res. 40595 (búsquedas del 18/11/2026). Lo nuevo desde 2022 es de procedimiento de reporte
(Res. 14305 de 2024 y 1455 de 2025 de la Supertransporte; Circular 034 de 2026 de MinTrabajo) [V]. La ausencia de una
modificación es [I]: se buscó, no se encontró.

### 3.2 Normas de tránsito y de flota que el sistema debe respetar

| Norma | Artículo | Qué dice | Fuente |
|---|---|---|---|
| Ley 769 de 2002 | Art. 22 (mod. art. 197 Decreto 19 de 2012) | Licencia particular: 10 años hasta los 60, 5 años de 60 a 80, 1 año después de 80. Servicio público: 3 años hasta los 60, 1 año después. La renovación exige estar al día en multas en el RUNT [V] | http://www.secretariasenado.gov.co/senado/basedoc/ley_0769_2002.html |
| Ley 769 de 2002 | Art. 26 | Causales de suspensión y cancelación de la licencia [V] | Misma fuente |
| Ley 769 de 2002 | Art. 42 (adicionado por la Ley 2161 de 2021) | Todo vehículo debe tener SOAT vigente para transitar [V] | http://www.secretariasenado.gov.co/senado/basedoc/ley_0769_2002_pr001.html |
| Ley 769 de 2002 | Art. 50 (mod. art. 10 Ley 1383 de 2010) | El propietario **o tenedor** debe mantener el vehículo en óptimas condiciones mecánicas, ambientales y de seguridad [V] | Misma fuente |
| Ley 769 de 2002 | Art. 51 (mod. art. 201 Decreto 19 de 2012) | Revisión técnico-mecánica y de emisiones anual [V] | Misma fuente |
| Ley 769 de 2002 | Art. 52 (mod. art. 179 Ley 2294 de 2023) | Primera revisión: particulares nuevos (no motos) al quinto año desde la matrícula; públicos y motos a los dos años [V] | Misma fuente |
| Ley 769 de 2002 | Art. 53 (mod. art. 111 Decreto Ley 2106 de 2019 y Ley 2050 de 2020) | Certificado de revisión virtual, consultable en el RUNT [V] | Misma fuente |
| Ley 1843 de 2017 | Art. 8 | Fotodetección: el comparendo se envía al propietario dentro de 3 días hábiles de validado; el propietario debe mantener su dirección actualizada en el RUNT [V]. El parágrafo 1 (solidaridad del propietario) fue declarado inexequible (C-038 de 2020); el sistema ya lo usa como fundamento en `shared/argumentos.ts` [V en el código; la página del Senado muestra la nota de jurisprudencia] | http://www.secretariasenado.gov.co/senado/basedoc/ley_1843_2017.html |
| Ley 2251 de 2022 (D.O. 52.095, 14/07/2022) | Límites de velocidad | Urbana hasta 50 km/h; zonas escolares y residenciales hasta 30; carreteras nacionales y departamentales hasta 90; doble calzada sin pasos peatonales hasta 120; carga pública hasta 80 [V] | http://www.secretariasenado.gov.co/senado/basedoc/ley_2251_2022.html |
| Ley 1581 de 2012 | Arts. 3, 4, 5, 6, 9, 10, 17, 18, 25, 26 | Definiciones de responsable y encargado; principios (finalidad, libertad, seguridad, acceso restringido); datos sensibles (salud, biométricos) y su prohibición salvo excepciones; autorización previa e informada; casos sin autorización; deberes de responsable y encargado; RNBD; prohibición de transferir a países sin protección adecuada [V] | http://www.secretariasenado.gov.co/senado/basedoc/ley_1581_2012.html |

### 3.3 Quién es el obligado cuando el vehículo está en leasing o renting

Texto verificado de la Res. 40595, anexo, Capítulo I [V]:

- Flota: "vehículos automotores y no automotores puestos al servicio de la organización para el cumplimiento de sus
  funciones en los procesos estratégicos, misionales y de apoyo, ya sean vehículos propios, arrendados, en leasing,
  renting, entre otros".
- Conductores: "personas que utilizan un vehículo automotor y no automotor puesto al servicio de la organización".
- Colaboradores: trabajadores "independientemente de su forma de vinculación", incluidos contratistas y tercerizados.
- Desplazamientos laborales: los que hacen los colaboradores "para el cumplimiento de su contrato o funciones".

Inferencias [I]:

- El leasing y el renting aparecen del lado del **usuario** del vehículo: el locatario cuenta en su flota el vehículo
  que recibió en leasing o renting.
- El banco no cuenta en su PESV los vehículos que entregó, porque no están al servicio de sus procesos.
- Renting Colombia (la otra titular de la flota según `docs/BACKLOG.md`) presta el servicio de mantenimiento y
  trámites a sus clientes; para el PESV de esos clientes actúa como proveedor de la hoja de vida y del mantenimiento.
- Un locatario persona natural que usa el carro para sí no está obligado a PESV.

El equipo lo decidió con la Res. 40595: el obligado es el locatario (sección 12, decisión 1).

## 4. Qué exige operar el PESV en el día a día

### 4.1 Niveles (Res. 40595, Capítulo I) [V]

| Nivel | Misionalidad 1 (transporte) | Misionalidad 2 (otra actividad) |
|---|---|---|
| Básico | 11 a 19 vehículos o 2 a 19 conductores | 11 a 49 vehículos o 2 a 49 conductores |
| Estándar | 20 a 50 vehículos o 20 a 50 conductores | 50 a 100 vehículos o 50 a 100 conductores |
| Avanzado | más de 50 vehículos o más de 50 conductores | más de 100 vehículos o más de 100 conductores |

### 4.2 Los 24 pasos [V]

| Paso | Nombre | Fase | Niveles |
|---|---|---|---|
| 1 | Líder del diseño e implementación del PESV | Planear | Todos |
| 2 | Comité de seguridad vial | Planear | Estándar, avanzado |
| 3 | Política de seguridad vial | Planear | Todos |
| 4 | Liderazgo, compromiso y corresponsabilidad del nivel directivo | Planear | Todos |
| 5 | Diagnóstico | Planear | Todos |
| 6 | Caracterización, evaluación y control de riesgos | Planear | Todos |
| 7 | Objetivos y metas | Planear | Todos |
| 8 | Programas de gestión de riesgos críticos y factores de desempeño | Planear | Todos |
| 9 | Plan anual de trabajo | Hacer | Todos |
| 10 | Competencia y plan anual de formación | Hacer | Todos |
| 11 | Responsabilidad y comportamiento seguro | Hacer | Avanzado |
| 12 | Plan de preparación y respuesta ante emergencias viales | Hacer | Todos |
| 13 | Investigación interna de siniestros viales | Hacer | Estándar, avanzado |
| 14 | Vías seguras administradas por la organización | Hacer | Todos |
| 15 | Planificación de desplazamientos laborales | Hacer | Todos |
| 16 | Inspección de vehículos y equipos | Hacer | Todos |
| 17 | Mantenimiento y control de vehículos seguros y equipos | Hacer | Todos |
| 18 | Gestión del cambio y gestión de contratistas | Hacer | Estándar, avanzado |
| 19 | Archivo y retención documental | Hacer | Estándar, avanzado |
| 20 | Indicadores y reporte de autogestión | Verificar | Todos |
| 21 | Registro y análisis estadístico de siniestros viales | Verificar | Avanzado |
| 22 | Auditoría anual | Verificar | Todos |
| 23 | Mejora continua, acciones preventivas y correctivas | Actuar | Todos |
| 24 | Mecanismos de comunicación y participación | Actuar | Todos |

### 4.3 Operación diaria que exige la metodología [V salvo indicación]

- **Inspección preoperacional (paso 16):** procedimiento y registro diario por vehículo usado en desplazamientos
  laborales, con responsables de hacerla y de controlarla; se conservan los registros del último año.
- **Mantenimiento (paso 17):** plan de mantenimiento preventivo alimentado por las inspecciones, los reportes, los
  riesgos y el manual del fabricante; hoja de vida de cada vehículo con historial de adquisición, responsables de las
  reparaciones, repuestos usados y trazabilidad del mantenimiento.
- **Conductores (pasos 10 y 11):** competencias por cargo crítico, plan anual de formación; en avanzado, procedimientos
  de contratación con pruebas teóricas y prácticas y exámenes médicos, y evaluación anual del comportamiento con
  siniestros, infracciones, quejas y capacitaciones.
- **Programas mínimos (paso 8):** velocidad segura, prevención de fatiga, prevención de distracción, cero tolerancia a
  alcohol y sustancias, protección de actores viales vulnerables.
- **Siniestros (pasos 12, 13 y 21):** plan de emergencias con simulacro al menos anual; investigación interna con causas
  inmediatas y raíz; en avanzado, registro estadístico por nivel de pérdida (pirámide de la seguridad vial),
  separando desplazamientos laborales de los no laborales. Los conductores deben reportar todo siniestro ocurrido al
  servicio de la organización (paso 18).
- **Rutas y velocidad (paso 15):** planificación de desplazamientos con puntos críticos, horarios, tiempos de
  conducción, velocidades seguras, paradas y controles en ruta; menciona tecnologías GPS u OBC.
- **Contratistas (paso 18):** protocolo para exigir PESV a contratistas obligados y disposiciones mínimas para
  terceros: requisitos de vehículos y conductores, entrega de historiales, documentación vigente, inspecciones
  preoperacionales, reporte de siniestros; mecanismo para evaluar el cumplimiento de requisitos de conductores,
  vehículos y propietarios; manejo de datos personales según la Ley 1581.
- **Archivo (paso 19):** retención de evidencias por al menos 5 años (preoperacionales: 1 año), con Ley 1581.
- **Auditoría (paso 22):** al menos una auditoría interna anual, con auditores independientes del líder del PESV.
- **Comunicación (paso 24):** al menos trimestral.

### 4.4 Indicadores mínimos (Tabla 10) [V]

| # | Indicador | Fórmula | Frecuencia | Niveles |
|---|---|---|---|---|
| 1 | Tasa de siniestros por nivel de pérdida, TSV(n) | siniestros del trimestre por nivel x 5.000.000 / km recorridos por la flota en el trimestre | Trimestral y año | Todos |
| 2 | Costo de siniestros por nivel de pérdida, SSV(n) | costos directos e indirectos por trimestre y nivel | Trimestral y año | Estándar, avanzado |
| 3 | Riesgos identificados (RSVI) y gestión de riesgos (GRV) | diferencia entre fin e inicio de año de riesgos totales y de riesgos de valoración alta | Anual | Todos |
| 4 | Cumplimiento de metas, CM PESV | metas alcanzadas / metas definidas x 100 | Trimestral y año | Todos |
| 5 | Cumplimiento del plan anual | actividades ejecutadas / programadas x 100 | Trimestral y año | Todos |
| 6 | Exceso de jornada de conductores, %EJLC | excesos de jornada diaria / días trabajados x 100 | Mensual y año | Todos |
| 7 | Cobertura del programa de velocidad, GVE | vehículos en el programa / vehículos de desplazamiento laboral x 100 | Mensual y año | Estándar, avanzado |
| 8 | Excesos de velocidad laboral, ELVL | desplazamientos con exceso / desplazamientos x 100 | Mes y año | Avanzado |
| 9 | Inspecciones preoperacionales, IDP | vehículos inspeccionados / vehículos que trabajan x 100 | Mes y año | Todos |
| 10 | Cumplimiento del mantenimiento preventivo, CPMVh | mantenimientos ejecutados / programados x 100 | Trimestral y año | Todos |
| 11 | Cumplimiento del plan de formación | capacitaciones ejecutadas / programadas x 100 | Trimestral y año | Todos |
| 12 | Cobertura del plan de formación | colaboradores capacitados / colaboradores x 100 | Trimestre y año | Todos |
| 13 | No conformidades de auditoría cerradas | cerradas / identificadas x 100 | Anual | Todos |

El reporte anual (paso 20) incluye además los datos de la organización, del líder, del representante legal, número de
vehículos, colaboradores y contratistas, objetivos, metas, programas, **el número de infracciones por tipo o código de
infracción de los conductores de la organización (literal k)** y copia del último informe de auditoría [V].

Observación [I]: los indicadores 1, 6, 7 y 8 necesitan kilometraje, jornada y velocidad, que en la práctica solo da la
telemetría. El indicador 1 no se puede calcular sin kilómetros recorridos.

## 5. Gestión efectiva de flota

### 5.1 Componentes [I salvo indicación]

| Componente | Qué es | Fuente de dato habitual |
|---|---|---|
| Costo total de propiedad | Adquisición o canon, depreciación, seguros, SOAT, impuesto, mantenimiento, llantas, combustible, multas, siniestros y valor de salida, por vehículo y por kilómetro | Contabilidad, talleres, aseguradora, el propio sistema (multas, impuesto) |
| Documentos | SOAT (art. 42), revisión técnico-mecánica (arts. 51 y 52), impuesto departamental, licencia de tránsito, pólizas | RUNT, portales departamentales, aseguradora |
| Telemetría | Posición, kilometraje u odómetro, velocidad, eventos de conducción, horas motor, alertas de diagnóstico | Proveedor GPS (Satrack, Geotab y otros) |
| Consumo | Litros o galones por kilómetro, costo por kilómetro | Tarjetas de combustible, telemetría |
| Disponibilidad | Días que el vehículo puede operar frente a días en taller, inmovilizado o en trámite | Talleres, patios, siniestros |
| Ciclo de vida | Compra, entrega, devolución, venta, chatarrización; cambio de propietario | Contratos, RUNT |

El mercado trata el costo total de propiedad como función estándar: Fleetio lo incluye en todos sus planes
(https://www.fleetio.com/pricing) [V].

### 5.2 Cómo cambia en leasing y renting con conductor tercero [I]

- **Leasing financiero:** el banco es propietario inscrito; el locatario usa, mantiene y paga. Al banco le importa:
  multas e impuestos que llegan a su nombre, que el SOAT y la revisión estén vigentes (el art. 50 hace responsable al
  "propietario o tenedor"), siniestros que deterioran la garantía, y el valor del activo al final.
- **Renting:** la arrendadora presta el mantenimiento, los trámites y la asistencia; el cliente usa. Renting Colombia
  declara en su sitio que "se encarga de todos los trámites administrativos y de tránsito", que monitorea "hábitos de
  conducción" con alertas en tiempo real, más de 30.000 vehículos en flota activa y un portal de clientes
  (https://www.rentingcolombia.com/) [V]. En renting la hoja de vida y el mantenimiento ya existen en el sistema de la
  arrendadora; el valor es reunirlos con multas, impuestos y documentos.
- **Conductor tercero:** el banco no lo emplea ni lo administra; no puede exigirle preoperacionales ni capacitación
  directamente. Lo que sí puede es exigirle al locatario, por contrato, que mantenga el vehículo y reporte siniestros,
  y medir si cumple.

## 6. Matriz: requisito frente a lo que el sistema cubre hoy

Leyenda: Sí / Parcial / No. "Banco" indica si el requisito le aplica al banco sobre la flota entregada [I].

| Requisito | Norma | Banco | Hoy | Evidencia en el código |
|---|---|---|---|---|
| Inventario de flota por empresa | Ley 1503 art. 12; Res. 40595 cap. I | Sí | Sí | `migrations/0008_empresas_cartera.sql` (vehiculos), `client/src/pages/Flota.tsx` |
| Datos del vehículo (clase, servicio, modelo, cilindraje, matrícula) | Res. 40595 paso 17 (hoja de vida) | Sí | Parcial | `migrations/0030_vehiculo_matricula.sql`; falta línea, marca, VIN, fecha de compra, valor |
| Vencimiento de SOAT | Ley 769 art. 42 | Sí | Sí | `server/vencimientos.ts`, `server/documentosVehiculo.ts`, `migrations/0021_vencimientos.sql` |
| Vencimiento de revisión técnico-mecánica | Ley 769 arts. 51 y 52 | Sí | Sí | Mismos archivos |
| Impuesto vehicular | Estatutos departamentales | Sí | Parcial (8 de 28 departamentos) | `server/impuestos.ts`, `server/impuestos/*`, `docs/BACKLOG.md` |
| Comparendos de la flota | Ley 769; Ley 1843 | Sí | Sí | `server/simit.ts`, `server/registro.ts`, `server/seguimiento.ts`, `migrations/0002`, `0003`, `0008` |
| Defensa jurídica (derechos de petición, insistencias) | Ley 1755 de 2015 (no revisada aquí) | Sí | Sí | `server/peticiones.ts`, `server/insistencias.ts`, `shared/argumentos.ts` |
| Cámaras autorizadas y puntos de fotodetección | Ley 1843 | Sí | Sí | `server/camaras.ts`, `server/puntos.ts`, `migrations/0020`, `0023` |
| Cambio de infractor | Ley 1843 art. 8 | Sí | Sí | `server/traslados.ts`, `migrations/0024_traslados.sql` |
| Atribución del comparendo al contrato y recobro | Contrato de leasing | Sí | Sí | `server/contratos.ts`, `migrations/0022_contratos.sql` |
| Portal del locatario | Contrato; Res. 40595 paso 18 (entrega de historiales) | Sí | Parcial (solo comparendos) | `server/locatario.ts`, `migrations/0028_enlaces_locatario.sql` |
| Conductores por código y vencimiento de licencia | Ley 769 art. 22; Res. 40595 pasos 10, 11 y 18 | Del locatario | Parcial (sin verificar la licencia en el RUNT; carga por archivo) | `server/conductores.ts`, `migrations/0029_conductores.sql` |
| Infracciones por código de los conductores | Res. 40595 paso 20 literal k | Del locatario | Parcial (hay conteo por código por empresa y por conductor; no hay salida con el formato del reporte) | `server/estadisticas.ts` (consulta de códigos), `server/conductores.ts` |
| Alertas y tareas del día | Res. 40595 paso 24 | Sí | Sí | `server/tareas.ts`, `server/alertas.ts`, `migrations/0017_resumen_por_correo.sql` |
| Informe gerencial | Res. 40595 paso 20 (análisis por el comité) | Sí | Parcial (solo comparendos) | `server/informeGerencial.ts`, `server/estadisticas.ts` |
| Integración con el sistema del cliente | No normativo | Sí | Sí | `server/apiPublica.ts`, `server/avisos.ts`, `server/integraciones.ts` |
| Aprobaciones y trazabilidad | Res. 40595 paso 19 | Sí | Sí | `server/aprobaciones.ts`, tabla `audit_log` (`migrations/0001_usuarios.sql`) |
| Datos personales cifrados, mínimos y auditados | Ley 1581 arts. 4 y 17 | Sí | Sí (solo tenedor) | `server/cifrado.ts`, `migrations/0032_tenedor.sql` |
| Inspección preoperacional | Res. 40595 paso 16; indicador 9 | No (locatario) | No | Sin rastro en el código |
| Plan de mantenimiento y hoja de vida | Ley 1503 art. 12 num. 4; Res. 40595 paso 17; indicador 10 | Parcial (garantía del activo) | No | Sin rastro en el código |
| Kilometraje y telemetría | Res. 40595 pasos 8 y 15; indicadores 1, 6, 7 y 8 | No (locatario) | No | Sin rastro en el código |
| Registro de siniestros | Res. 40595 pasos 12, 13 y 21; indicadores 1 y 2 | Sí (daño al activo, póliza) | No | Sin rastro en el código |
| Costo por vehículo y por contrato | Gestión de flota | Sí | Parcial (multas, impuesto, recobro) | `server/estadisticas.ts`, `server/contratos.ts`; faltan mantenimiento, seguros, siniestros |
| Ciclo de vida del activo (alta, baja, venta) | Gestión de flota | Sí | Parcial (`documentos_resultado = 'otro_propietario'` detecta ventas) | `migrations/0021_vencimientos.sql`; 512 placas "a nombre de otro propietario" en `docs/BACKLOG.md` |
| Capacitación y plan de formación | Res. 40595 paso 10; indicadores 11 y 12 | No (locatario) | No | Sin rastro |
| Plan anual, metas, programas, matriz de riesgos | Res. 40595 pasos 5 a 9; indicadores 3, 4 y 5 | Solo para el PESV propio del banco | No | Sin rastro |
| Auditoría anual y acciones correctivas | Res. 40595 pasos 22 y 23; indicador 13 | Solo para el PESV propio | No | Sin rastro |
| Reporte anual de autogestión | Res. 40595 paso 20; Circular 034 de 2026 | Solo para el PESV propio | No | Sin rastro |
| Retención 5 años de evidencias | Res. 40595 paso 19 | Sí | Parcial (la base guarda la historia; no hay política de retención declarada por tipo de registro) | `migrations/` en general |

## 7. Mapa del mercado (páginas públicas, 18/11/2026)

| Producto | Enfoque | Funciones públicas relevantes | Precio publicado | Fuente |
|---|---|---|---|---|
| MiPESV | Software PESV para empresas de cualquier sector | Autoevaluación de los 24 pasos, plan de trabajo, preoperacional por celular sin instalar aplicación, mantenimiento preventivo, conductores y documentos, siniestros con análisis causal, indicadores automáticos, informe anual, portal de contratistas sin cuenta, asistentes automáticos de redacción | Básico 149.000 COP/mes; Estándar 289.000; Avanzado 499.000; módulo analítico +120.000 COP/mes; prueba de 30 días | https://mipesv.com/ |
| Festcar | Empresas de transporte de carga y pasajeros | PESV con indicadores, preoperacional con foto, firma y ubicación, mantenimiento por kilometraje del GPS, hoja de vida con costos, conductores (licencias consultadas cada noche, alcoholimetría, capacitaciones), sincronización con el RUNT, consulta mensual de comparendos, reportes VIGIA, combustible, GPS propio | 450.000 COP/mes hasta 50 vehículos; 790.000 de 51 a 100; 1.290.000 de 101 a 250; más de 250 a cotización; GPS +30.000 COP por vehículo al mes | https://festcar.co/ y https://festcar.co/vigia-supertransporte |
| cloudFleet | Mantenimiento y gestión de flota (Colombia y región) | Mantenimiento, checklist, combustible, documentos de vehículo, conductor y proveedor, neumáticos, compras e inventarios, viajes y anticipos | Estándar 5 USD y Pro 7 USD por vehículo al mes | https://cloudfleet.com/plans |
| Fleetio | Gestión de flota internacional (referencia) | Inspecciones, mantenimiento, órdenes de trabajo, combustible, costo total de propiedad, documentos, integraciones de telemetría, API y webhooks desde el plan Professional | 4 a 10 USD por vehículo al mes | https://www.fleetio.com/pricing |
| Satrack | Telemetría y GPS en Colombia | Excesos de velocidad, frenadas y aceleraciones, recorridos, horarios no autorizados, fatiga, cámaras; menciona el PESV; no menciona API en esa página | A cotización | https://satrack.com/co/faqs/seguridad-vehicular-y-seguridad-vial/ |
| Geotab | Telemetría internacional | SDK y API MyGeotab con dispositivos, viajes, ubicaciones, mediciones del motor, fallas, reglas, mantenimiento; los resultados dependen del usuario autenticado del cliente | No revisado | https://developers.geotab.com/myGeotab/introduction/ |
| Otros con página PESV encontrada (sin revisar a fondo) | PESV o ISO 39001 | Verifty, Sistegra, Ingenio Vial, Answer CPI, Steel, Bigo-PESV, AZ Smart (CeSem) | No revisado | Resultados de búsqueda del 18/11/2026 |

Lectura del mercado [I]:

- Todos están construidos para que **la empresa que opera** gestione su propia flota y sus conductores. Ninguno de los
  revisados se presenta como herramienta para **el propietario financiero** (banco o arrendadora) que tiene miles de
  vehículos en manos de terceros.
- La consulta de comparendos en el mercado es un listado mensual (Festcar). El sistema ya hace más: seguimiento
  diario, defensa jurídica, cámaras autorizadas, cambio de infractor, atribución al contrato, recobro y portal del
  locatario. Esa es la diferencia que hay que proteger.
- El precio por vehículo del mercado (5 a 10 USD) no se traslada a una flota de 4.600 que no se opera: el valor para
  el banco es reducir pérdida (multas, impuestos, siniestros, activos sin control), no digitalizar preoperacionales.

## 8. Propuesta de módulos, por prioridad

Todo lo hace "el sistema". Ninguno de estos módulos guarda nombres ni documentos de conductores salvo donde se dice.

### Prioridad 1: control del activo para el banco (valor inmediato)

1. **Ficha del activo.** Una página por placa que reúne lo que hoy está en pantallas separadas: contrato vigente,
   locatario (por referencia), estado del propietario en el registro, SOAT, revisión, impuesto por vigencia,
   comparendos, recobro y alertas. Agrega marca, línea, VIN, fecha de entrega y valor, cargados por archivo.
   Responde la pregunta "¿qué riesgo tiene hoy este vehículo?".
2. **Conciliación del inventario.** Convierte los 512 vehículos "a nombre de otro propietario" y los 2.770 sin
   verificar en una cola de trabajo con estados (vendido, traspasado, a otra sociedad, por aclarar) y fecha de baja.
3. **Siniestros declarados.** Registro por placa del siniestro que reporta el locatario o la aseguradora: fecha,
   lugar, tipo, nivel de pérdida (pirámide de la Res. 40595), costo, estado del reclamo, evidencia adjunta. Los
   lesionados se registran como número, no como personas. Base para los indicadores 1 y 2 del locatario y para el
   riesgo del banco.
4. **Cumplimiento contractual del locatario.** Tablero por contrato: comparendos pendientes, recobro, documentos
   vencidos, impuesto en mora, siniestros. Semáforo por locatario y aviso automático al locatario por el portal.
5. **Costo por vehículo y por contrato.** Suma de multas, impuesto, intereses de mora y, cuando entren, siniestros y
   mantenimiento. Primer paso hacia el costo total de propiedad.

### Prioridad 2: carpeta PESV del vehículo para el locatario

6. **Portal del locatario ampliado.** El enlace de solo lectura que ya existe muestra, además de comparendos: SOAT,
   revisión, impuesto, siniestros declarados, y el **informe de infracciones por código** del año con el formato del
   literal k del paso 20, listo para que el locatario lo use en su reporte anual.
7. **Hoja de vida y mantenimiento declarado.** Carga por archivo o por la API (`server/apiPublica.ts`) de los
   mantenimientos que hace el taller o Renting Colombia: fecha, kilometraje, tipo (preventivo o correctivo),
   repuestos, taller. Cubre lo que el paso 17 pide en la hoja de vida y alimenta el indicador 10 del locatario.
8. **Kilometraje.** Lectura periódica del odómetro por archivo, por el taller o por telemetría cuando exista. Sin
   kilometraje no hay tasa de siniestralidad (indicador 1).

### Prioridad 3: solo si el banco lo pide

9. **PESV propio completo.** Los 24 pasos con su evidencia, plan anual, metas, programas, matriz de riesgos,
   indicadores de la Tabla 10, auditoría, acciones correctivas y el borrador del reporte anual al Ministerio del
   Trabajo. Es el producto que ya vende el mercado; solo tiene sentido si el banco quiere uno integrado con el resto.
10. **Telemetría.** Integración con el proveedor GPS que ya tenga contratado la flota (renting) para excesos de
    velocidad, jornada y kilometraje. Requiere resolver antes el tratamiento de datos (sección 10).
11. **Conductores con verificación.** Verificar la licencia en el registro de tránsito exige el documento del
    conductor; solo con autorización documentada del titular o instrucción del responsable, cifrado como el tenedor.

## 9. Modelo de datos esbozado

Siguiendo las convenciones del proyecto (`empresa_id` en todo, códigos internos en vez de personas, SQL numerado).
Esbozo, no migración.

```sql
-- Prioridad 1
ALTER TABLE vehiculos
  ADD COLUMN marca text, ADD COLUMN linea text, ADD COLUMN vin text,
  ADD COLUMN entregado date, ADD COLUMN valor_activo numeric(14, 2),
  ADD COLUMN estado_activo text CHECK (estado_activo IN ('activo', 'por_aclarar', 'vendido', 'traspasado', 'baja')),
  ADD COLUMN baja_at date;

CREATE TABLE siniestros (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL,
  ocurrido date NOT NULL,
  municipio text,
  tipo text CHECK (tipo IN ('choque_simple', 'heridos_leves', 'heridos_graves', 'fatalidad', 'hurto', 'otro')),
  heridos integer NOT NULL DEFAULT 0, fallecidos integer NOT NULL DEFAULT 0,  -- números, nunca personas
  laboral boolean,                     -- desplazamiento laboral o no, lo declara el locatario
  costo_directo numeric(14, 2), costo_indirecto numeric(14, 2),
  reclamo_estado text, origen text CHECK (origen IN ('locatario', 'aseguradora', 'empresa')),
  created_at timestamptz NOT NULL DEFAULT now()
);
-- El contrato vigente se obtiene igual que para comparendos (contratos por placa y fecha).

-- Prioridad 2
CREATE TABLE mantenimientos (
  id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL,
  fecha date NOT NULL,
  kilometraje integer CHECK (kilometraje >= 0),
  tipo text NOT NULL CHECK (tipo IN ('preventivo', 'correctivo')),
  descripcion text, repuestos text, taller text, costo numeric(14, 2),
  programado boolean NOT NULL DEFAULT false,   -- para el indicador 10: programado frente a ejecutado
  origen text CHECK (origen IN ('archivo', 'api', 'taller')),
  created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE lecturas_odometro (
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL,
  leido date NOT NULL,
  kilometraje integer NOT NULL CHECK (kilometraje >= 0),
  origen text CHECK (origen IN ('archivo', 'taller', 'telemetria', 'revision')),
  PRIMARY KEY (empresa_id, placa, leido)
);

CREATE TABLE costos_vehiculo (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  empresa_id integer NOT NULL REFERENCES empresas (id),
  placa text NOT NULL,
  fecha date NOT NULL,
  rubro text NOT NULL CHECK (rubro IN ('multa', 'impuesto', 'soat', 'revision', 'seguro', 'mantenimiento', 'siniestro', 'combustible', 'otro')),
  valor numeric(14, 2) NOT NULL,
  referencia text                         -- número de comparendo, vigencia, factura
);
-- Multas e impuesto pueden ser vistas sobre cartera e impuestos en vez de copias.

-- Prioridad 3 (PESV propio), tablas mínimas
-- pesv_pasos (empresa, paso 1..24, estado, evidencia, revisado_at)
-- pesv_metas, pesv_actividades (plan anual), pesv_indicadores (periodo, indicador 1..13, numerador, denominador)
-- pesv_hallazgos (auditoría, acción correctiva, cierre)
```

## 10. Integraciones posibles

| Integración | Para qué | Estado | Verificable |
|---|---|---|---|
| SIMIT, consulta pública por placa | Comparendos | Ya en uso (`server/simit.ts`) | Sí, página pública |
| Datos abiertos, historial de multas SIMIT (datos.gov.co, conjunto 72nf-y4v3) | Pagos | Ya en uso (`server/datosAbiertos.ts`) | Sí, conjunto abierto |
| Registro de ubicaciones autorizadas de cámaras | Defensa jurídica, puntos | Ya en uso (`server/camaras.ts`) | Sí |
| Servicio de consultas de la casa (registro de tránsito por placa y NIT) | SOAT, revisión, propietario, datos del vehículo | Ya en uso (`server/documentosVehiculo.ts`) | Sí, por placa con el NIT de la empresa |
| Portales departamentales de impuesto | Impuesto | 8 de 28 conectados (`docs/BACKLOG.md`) | Sí, portal por portal |
| Formulario de reporte PESV del Ministerio del Trabajo | Reporte anual del PESV propio | Formulario en línea (Circular 034 de 2026); no tiene API publicada [V el formulario, I la falta de API] | El sistema puede preparar las cifras; la carga la hace una persona |
| SINST VIGIA 2, módulo PESV | Solo para vigilados de la Supertransporte | No aplica al banco [I] | Manual público del módulo: https://transformaciondigital.supertransporte.gov.co/documentos/2025/manuales/PESV/MANUAL-DE-USUARIO-MODULO-PESV.pdf |
| Telemetría (Geotab MyGeotab API y similares) | Kilometraje, velocidad, jornada | No existe | Documentación pública de Geotab; cada flota usa su propia cuenta |
| Sistema de Renting Colombia o de los talleres | Mantenimiento y hoja de vida | No existe | [D]: no hay API pública; la vía realista es archivo o la API del sistema (`server/apiPublica.ts`) en sentido inverso |
| Aseguradora del SOAT o de la póliza todo riesgo | Siniestros | No existe | [D] |

## 11. Riesgos

| Riesgo | Por qué | Mitigación propuesta |
|---|---|---|
| Datos personales de conductores terceros | El banco no es su empleador. Licencia, exámenes médicos (dato sensible, art. 5 Ley 1581), capacitaciones, siniestros con lesionados y ubicación son datos personales. Requieren finalidad, autorización previa (art. 9) y seguridad (art. 4) [V la norma, I la aplicación] | Mantener la regla del proyecto: el sistema trabaja por placa y por contrato; el conductor es un código interno; lesionados como números; lo que necesite un documento se guarda cifrado (`server/cifrado.ts`) y solo con instrucción documentada del banco, igual que el tenedor (`migrations/0032_tenedor.sql`) |
| Telemetría como vigilancia de personas | La posición y la conducta en vía de un conductor identificable son datos personales; el banco sería responsable o encargado según el contrato [I] | No integrar telemetría sin definir quién es responsable (locatario o arrendadora) y quién encargado (Kyverum); usar solo agregados por vehículo (kilómetros, número de excesos) |
| Rol de Kyverum frente a la Ley 1581 | Kyverum trata datos por cuenta del banco: es encargado (art. 3 literal d; deberes del art. 18) [I] | Contrato de transmisión con el banco; inventario de bases para el registro del banco ante el RNBD (art. 25) |
| Confundir el PESV del banco con el de sus locatarios | Si el sistema se vende como "PESV de la flota del banco", podría inducir al banco a asumir obligaciones de sus clientes [I] | Producto con dos caras separadas: control del activo (banco) y carpeta PESV del vehículo (locatario) |
| Retención | El paso 19 pide 5 años de evidencias; el sistema no tiene política declarada por tipo de registro [V la norma, I el código] | Definir retención por tabla en el mismo PR que la cree |
| Exactitud de fuentes públicas | SIMIT solo lista pendientes; los portales de impuesto difieren entre sí (`server/simit.ts`, `docs/BACKLOG.md`) [V en el código] | Mantener la regla de no rotular como pagado lo que solo dejó de figurar |
| Alcance comercial | El mercado PESV es amplio y barato; competir ahí no aprovecha la ventaja del sistema [I] | Priorizar lo que ningún competidor revisado hace para el propietario financiero |

## 12. Preguntas abiertas: decisiones del equipo (19/11/2026)

Las preguntas que antes quedaban "para el banco" las resolvió el equipo con fuentes públicas. Cada decisión dice qué
quedó en la plataforma. [V] verificado en la fuente; [I] inferido.

Fuentes: Ley 769 de 2002 (secretariasenado.gov.co, ley_0769_2002_pr003 y pr004); Estatuto Tributario arts. 817 a 837;
Ley 1066 de 2006 art. 5; Consejo de Estado, Sección Primera, 11/02/2016, rad. 11001-03-15-000-2015-03248-00; Ley 1503
de 2011 art. 12 (texto del Decreto Ley 2106 de 2019, art. 110); Resolución 40595 de 2022; Circular 0034 de 2026 de
MinTrabajo (D. O. 53.457); contrato de arrendamiento financiero de Bancolombia, versión 27, vigente desde el 7/6/2018
(enlazado en bancolombia.com, leasing, otros activos); términos y condiciones de Renting Colombia; datos.gov.co.

1. **Quién lleva el PESV de los vehículos en leasing o renting.** La Res. 40595 cuenta los vehículos "puestos al
   servicio de la organización ... propios, arrendados, en leasing, renting" [V]. Están al servicio del locatario, no
   del banco: el obligado es el locatario [I]. Excepción: si el banco presta renting con conductor, contrata
   conductores y queda obligado por esa vía [I]. No se encontró un PESV público de Bancolombia [V, búsqueda en
   bancolombia.com/sostenibilidad]. En la plataforma: el módulo PESV lo dice en su aviso y la carpeta PESV del vehículo
   (portal del locatario) le entrega al locatario lo que pide el paso 5 y el literal k del paso 20.
2. **Leasing frente a renting.** El registro de tránsito los separa por propietario: Bancolombia NIT 890.903.938-8
   (leasing) y Renting Colombia NIT 811.011.779-8 (renting) [V, política de datos de bancolombia.com]. Decisión:
   cada sociedad es una empresa distinta en la plataforma, con su flota, sus contratos y su PESV; no se mezclan.
3. **Qué obliga el contrato de leasing.** Cláusula 13.E: el locatario paga multas, fotomultas, impuestos y tasas y
   envía soportes en 5 días; 13.G: si el banco paga, el locatario reembolsa con el costo del trámite; 13.J:
   mantenimiento y reparaciones; 13.P: permisos y certificados vigentes; 13.T y 17: siniestros y seguros; 16: guarda
   y responsabilidad por accidentes; 20.A: incumplir cualquier obligación es justa causa de terminación; 36:
   suspensión del uso con bloqueo remoto [V]. En la plataforma: el cumplimiento por contrato mide esas obligaciones
   (comparendos, impuesto, documentos, siniestros) y el indicador «Contratos con causal» cuenta los contratos con un
   vehículo en riesgo alto. El bloqueo remoto no se automatiza: es decisión de una persona del banco.
4. **Archivos de Renting Colombia.** Renting Colombia no gestiona multas (su canon no las incluye) y tiene un portal de
   clientes con sesión, sin API pública [V]. Decisión: la plataforma recibe mantenimientos, kilometraje y siniestros con
   las plantillas de carga que ya existen en Activos (formato propio, archivo mensual) o por la API de la plataforma;
   no se construye una integración contra un portal con sesión.
5. **Telemetría.** Renting Colombia ofrece "Telemetría Inteligente" y el contrato de leasing permite al banco exigir
   dispositivos de ubicación (13.L) [V]. Decisión: solo agregados por vehículo (kilómetros, excesos) por archivo o API;
   nunca trazas de conductores identificables (sección 11).
6. **Carpeta PESV como servicio.** Construida: va incluida en el enlace del locatario que ya existía, sin costo
   adicional, con PDF descargable.
7. **Datos de conductores.** La autorización del banco para tenedores y conductores quedó confirmada el 18/11/2026.
   El portal del locatario sigue sin mostrar datos de conductores: el locatario los tiene de primera mano y el enlace
   no tiene usuario propio; mostrarlos exigiría acceso con cuenta y registro de cada consulta (Ley 1581, arts. 4 f y
   13 c) [I].
8. **Indicadores de la gerencia.** Construidos en Activos: exposición por comparendos, recobro al locatario,
   siniestralidad por 100 vehículos, documentos vencidos, activos sin control y contratos con causal. Cada uno lleva a
   la lista que lo explica.
9. **Siniestros de las aseguradoras.** Fasecolda opera bases gremiales (SIRAS, SISA) sin formato público por placa;
   datos.gov.co solo tiene agregados sin placa (6jmc-vaxk, dr5c-eewa, rs3u-8r4q, ybqk-8s42) [V]. Decisión: la carga
   de siniestros de Activos es el formato de intercambio; reconoce las columnas usuales de las aseguradoras y descarta
   nombres y documentos de personas.
10. **Cobro coactivo, prescripción y caducidad.** Revisado contra la norma: la plataforma ya aplica la prescripción de
    3 años desde el hecho (art. 159), la interrupción con el mandamiento de pago notificado en término, la nueva
    prescripción de 3 años desde el mandamiento (art. 818 ET, Consejo de Estado 2016) y la caducidad de un año (seis
    meses antes del 14/7/2017, art. 161). Sin cambios: coincide con el criterio del equipo jurídico [V].
11. **Portal de impuesto del Huila.** vehiculos.huila.gov.co no responde ni por la salida colombiana (19/11/2026,
    HTTP y HTTPS); www.huila.gov.co sí. Está caído, no bloqueado por país [V]. La plataforma no lo marca como al día:
    pide el estado de cuenta por archivo. Se conecta cuando vuelva a responder.
12. **Pendientes heredados.** Los vehículos a nombre de otro propietario están en la cola de conciliación de Activos.
    Las cuentas de los portales de Atlántico, Santander, Meta y Magdalena y la liquidación de Antioquia son
    credenciales del banco en esos portales: la plataforma no las crea ni las escribe.

## 13. Revisión de la página pública de MiPESV

Revisión de https://mipesv.com/ (18/11/2026): se guardó el HTML de la portada (146.989 bytes). Generador observado en el HTML: Next.js servido con identificador de despliegue `dpl_` (36
referencias a `_next/static`), sin meta `generator`. Se bajó solo el JavaScript propio de la página,
`/_next/static/chunks/app/page-73ddf8fbd637187b.js` (52.756 bytes, SHA-256
`b86823bf8b6b121b01a33611b8d19368438b1fce53254f14dd36f423e94f445d`), y se analizó de forma estática, sin ejecutarlo.

- Observado: el fragmento es la página de presentación; la única ruta de servidor que aparece es
  `/api/notifications/new-suggestion`.
- No se infiere nada sobre el producto interno: un análisis estático de la página pública no muestra la aplicación
  detrás del ingreso, y no se intentó entrar.

