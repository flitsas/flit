# F2 · [ trámites ] Recepción del lote y plantilla zip

Épica #14676. Tag `DOR`. Sprint: siguiente al activo. AssignedTo: Willyn Londoño Calle. 4 HUs · 17 SP.

## OBJETIVO
Recibir de forma segura los archivos de un lote (suelta por trámite o zip con plantilla), guardarlos de manera temporal y ofrecer la plantilla descargable.

## DESCRIPTION
Se crea el modelo de datos del lote (tenant, RLS), la recepción de archivos por trámite y por zip con validaciones (tipo, 20 MB por archivo, 100 trámites, zip seguro), la generación de `plantilla-carga.zip` con carpetas `ID_placa/` y `faltantes.txt`, y la limpieza de temporales. Nada se adjunta a un trámite todavía.

## CRITERIOS FUNCIONALES
- Un lote pertenece a un usuario y a un tenant; solo ese usuario lo ve.
- Acepta PDF, JPG, PNG, WEBP hasta 20 MB por archivo, zip hasta 200 MB por defecto (configurable por Super Admin en Plataforma, ver F4) y hasta 100 trámites.
- Servicio agnóstico del canal: el lote guarda su canal/origen (mismo criterio de la Épica #14296), se crea por API sin depender de la UI y admite clave de idempotencia por envío. Los canales distintos al listado NO se construyen en esta épica.
- Zip: solo se lee el ID de la carpeta; la placa es ayuda visual.
- Zip seguro: sin rutas fuera de la raíz, sin bombas de descompresión.
- La plantilla incluye nombre de archivo sugerido por tipo faltante.
- Los temporales se borran al cancelar o a los 7 días sin actividad.

---

## HU 2.1 · [DATOS] Schema del lote de carga de documentos
**Capa:** DATOS (agente `database-agent`). **SP:** 3. **Dependencias:** ninguna (ola 0). Cumple `db-schema-validator`.

**Como** equipo técnico **quiero** tablas para lotes e ítems **para** persistir el avance y la revisión sin tocar las tablas de adjuntos.

**AC**
```gherkin
Escenario: Tablas con tenant y RLS
  Cuando se aplica la migración
  Entonces existen las tablas de lote y de ítem con tenant_id NOT NULL, RLS activa y política por tenant

Escenario: Contenido del lote
  Entonces el lote guarda usuario, canal/origen (catálogo alineado con el de la Épica #14296; hoy solo «listado»), modo (por_trámite o zip), modo de confirmación (manual o automatica_por_regla), clave de idempotencia (única por tenant y canal), estado, contadores, ocr_aplicado (valor del interruptor al crear) y fechas de creación, actividad y expiración
  Y una restricción de unicidad impide dos lotes con la misma clave de idempotencia en el mismo tenant y canal
  Y el ítem guarda trámite destino (nullable), nombre de archivo, ubicación temporal, tipo propuesto, fuente del tipo (nombre, ocr, manual), veredicto OCR, estado y motivo

Escenario: Índices
  Entonces hay índices en las FK y en (tenant_id, usuario, estado) y en expiración

Escenario: Migración descubrible
  Entonces la migración incluye su Designer.cs o atributos [DbContext]/[Migration] y corre de cero y sobre una base ya migrada

Escenario: Reversión
  Cuando se revierte la migración
  Entonces las tablas nuevas se eliminan sin afectar ProcedureInstanceAttachment
```
**NFR:** sin cambios en tablas existentes; DDL numerado con el siguiente libre (revisar reservados antes).
**Manual:** N/A — esquema interno.

---

## HU 2.2 · [BACKEND] Recepción de archivos del lote por trámite y por zip
**Capa:** BACKEND. **SP:** 8. **Dependencias:** 2.1, 1.3, 4.1 (límite de zip).

**Como** usuario **quiero** subir mis archivos por trámite o en un zip **para** que el sistema los guarde temporalmente y arranque el análisis.

**AC**
```gherkin
Escenario: Crear lote por trámite
  Dado 5 trámites elegibles seleccionados
  Cuando creo el lote con 8 archivos asignados a esas filas
  Entonces el lote queda en estado "recibido" con 8 ítems, cada uno atado al trámite de su fila

Escenario: Crear lote por zip
  Dado un zip con carpetas FT1-0000101_AAA123/ y FT1-0000102_BBB456/
  Cuando lo subo
  Entonces cada archivo se asocia al trámite cuyo ID está en el nombre de la carpeta
  Y la placa del nombre de carpeta no se usa para decidir

Escenario: Carpeta con ID no seleccionado
  Dado una carpeta con un ID que no está entre los seleccionados
  Entonces sus archivos quedan sin trámite asignado, para resolverse en la revisión
  Y no se revela si ese ID existe en otra compañía

Escenario: Archivo inválido
  Cuando subo un .exe, un archivo vacío o uno de más de 20 MB
  Entonces ese archivo se rechaza con motivo exacto y el resto del lote sigue

Escenario: Límite de tamaño del zip
  Dado el límite de zip vigente (200 MB por defecto, configurable por Super Admin)
  Cuando subo un zip mayor
  Entonces recibo un rechazo claro que indica el límite vigente y no se crea el lote

Escenario: Identificación por ID o por placa además de la selección
  Dado una petición de API que identifica trámites por ID o por placa
  Entonces cada archivo se asocia al trámite resuelto dentro del alcance del solicitante
  Y una placa fuera de alcance o inexistente deja el archivo «sin asignar» sin revelar nada

Escenario: Idempotencia por envío
  Cuando el mismo canal repite el envío con la misma clave de idempotencia
  Entonces recibe el lote ya creado (200) y no se duplican lote ni archivos
  Y la misma clave en otro tenant o canal crea un lote distinto

Escenario: Canal y API sin UI
  Entonces el lote registra el canal de origen y se crea por la API de backend con token, sin depender del estado de la pantalla
  Y un canal no registrado en el catálogo recibe 400

Escenario: Zip hostil
  Cuando el zip contiene rutas con ".." o rutas absolutas
  Entonces esas entradas se descartan con motivo
  Y si la suma descomprimida excede el límite configurado, el zip se rechaza completo

Escenario: Más de 100 trámites
  Cuando el lote incluye 101 trámites
  Entonces recibo 400 con mensaje claro y no se crea el lote

Escenario: Trámite no elegible
  Dado que uno de los seleccionados pasó a Radicado
  Entonces no entra al lote y se informa con "estado no editable"

Escenario: Un lote activo por usuario
  Dado que ya tengo un lote en proceso
  Cuando creo otro
  Entonces recibo 409 con mensaje claro que apunta al lote activo

Escenario: Aislamiento
  Dado que otro usuario o tenant pide mi lote
  Entonces recibe 404
```
**NFR:** carga en streaming; el contrato OpenAPI documenta canal, clave de idempotencia e identificación por ID o placa; carga en streaming (sin cargar el zip entero en memoria); no usa `/ocr/lote` ni su límite de 32 MB; pruebas locales con otro bucket o mock del FileManager (no el de PDN).
**Manual:** N/A — la pantalla se documenta en las HUs de F5.

---

## HU 2.3 · [BACKEND] Plantilla zip con carpetas y faltantes.txt
**Capa:** BACKEND. **SP:** 3. **Dependencias:** 1.2.

**Como** usuario **quiero** descargar una plantilla con una carpeta por trámite **para** ordenar mis archivos antes de subirlos.

**AC**
```gherkin
Escenario: Plantilla de 3 trámites
  Dado 3 trámites seleccionados elegibles
  Cuando pido la plantilla
  Entonces recibo plantilla-carga.zip con una carpeta ID_placa/ por trámite
  Y cada carpeta trae faltantes.txt con el nombre de archivo sugerido por cada tipo faltante

Escenario: Prenda sin decisión
  Dado un trámite sin decisión de prenda
  Entonces su faltantes.txt no lista el documento de prenda y explica que se completa primero la decisión en el trámite

Escenario: Cámara de Comercio por rol
  Entonces el nombre sugerido incluye el rol del actor (por ejemplo vendedor o comprador)

Escenario: Trámite no visible
  Dado un ID de otra compañía en la petición
  Entonces no aparece carpeta ni pista de su existencia

Escenario: Nombre de carpeta seguro
  Entonces las carpetas solo usan caracteres seguros del ID y la placa

Escenario: 100 trámites
  Entonces la plantilla se genera en menos de 5 segundos sin N+1
```
**NFR:** reutiliza la consulta de 1.1; archivo generado en streaming.
**Manual:** N/A — se documenta en 5.3.

---

## HU 2.4 · [BACKEND] Expiración y limpieza de archivos temporales del lote
**Capa:** BACKEND. **SP:** 3. **Dependencias:** 2.1.

**Como** responsable de datos **quiero** que lo subido y no confirmado se borre **para** no retener documentos personales sin necesidad (Habeas Data).

**AC**
```gherkin
Escenario: Cancelación
  Cuando el usuario cancela un lote no confirmado
  Entonces se borran los archivos temporales y el lote queda "cancelado"

Escenario: Expiración
  Dado un lote no confirmado sin actividad hace 7 días
  Cuando corre la limpieza
  Entonces se borran sus archivos y queda "expirado"

Escenario: Lote confirmado
  Entonces tras la confirmación se borran los temporales de lo adjuntado y de lo descartado, sin tocar el adjunto definitivo

Escenario: Idempotencia
  Cuando la limpieza corre dos veces
  Entonces la segunda no falla ni borra nada adicional

Escenario: Aislamiento
  Entonces la limpieza solo borra objetos que pertenecen al lote
```
**NFR:** tarea programada con trazas; bucket de pruebas distinto al de PDN.
**Manual:** N/A — proceso interno.
