# F4 · [ trámites ] Interruptor global de OCR y límite de zip en la carga masiva

Épica #14676. Tag `DOR`. Sprint: siguiente al activo. AssignedTo: Willyn Londoño Calle. 2 HUs · 8 SP.

## OBJETIVO
Que el Super Admin pueda apagar y encender la lectura OCR de la carga masiva y fijar el tamaño máximo del zip, para todas las compañías, con motivo y auditoría.

## DESCRIPTION
Interruptor «Lectura OCR en la carga masiva» en la configuración de **Plataforma**, junto a la contingencia del proveedor RUNT. Junto a él, el límite de tamaño del zip (200 MB por defecto). Encendido por defecto. Apagado: los archivos se cargan sin OCR (tipo por nombre o selector). No afecta el OCR dentro del trámite.

## CRITERIOS FUNCIONALES
- Solo el Super Admin lo ve y lo cambia, y cada cambio exige un motivo.
- El límite de zip es configurable en el mismo lugar (por defecto 200 MB, mínimo y máximo definidos en la HU 4.1).
- Valor inicial encendido sin necesidad de configuración previa.
- Cambiarlo no altera el OCR dentro de cada trámite.
- Cada cambio queda auditado (quién, cuándo, valor anterior y nuevo, motivo).

---

## HU 4.1 · [BACKEND] Configuración global de Plataforma: OCR de la carga masiva y límite de zip
**Capa:** BACKEND. **SP:** 5. **Dependencias:** ninguna (ola 0).

**Como** Super Admin **quiero** un valor global de OCR y un límite de zip para la carga masiva **para** apagar el OCR ante un problema del proveedor o de costo y ajustar el tamaño del zip.

**AC**
```gherkin
Escenario: Valor por defecto
  Dado una instalación sin valor guardado
  Cuando se consulta el interruptor
  Entonces está encendido

Escenario: Cambiar con motivo
  Dado un Super Admin
  Cuando apaga el interruptor e indica un motivo
  Entonces el valor persiste, aplica a todas las compañías y los lotes nuevos nacen con OCR apagado

Escenario: Motivo obligatorio
  Cuando intenta cambiarlo sin motivo
  Entonces recibe 400 con mensaje claro y el valor no cambia

Escenario: Límite de zip por defecto
  Dado una instalación sin valor guardado
  Entonces el límite de zip es 200 MB

Escenario: Cambiar el límite de zip
  Cuando el Super Admin fija un valor dentro del rango permitido (entre 20 MB y 1 GB) y un motivo
  Entonces el valor persiste y la recepción (HU 2.2) lo aplica a los lotes nuevos
  Y un valor fuera de rango recibe 400

Escenario: Sin permiso
  Dado cualquier usuario que no sea Super Admin (Gestor, administrador de compañía, OT)
  Cuando intenta cambiarlo
  Entonces recibe 403

Escenario: Lectura por el worker
  Entonces cualquier usuario autorizado a cargar puede conocer el valor vigente solo como dato de la ventana de carga (sin poder cambiarlo)

Escenario: Auditoría
  Entonces el cambio registra quién, cuándo, valor anterior, valor nuevo y motivo

Escenario: No afecta el trámite
  Cuando está apagado
  Entonces el OCR dentro del trámite sigue funcionando igual
```
**NFR:** lectura con caché corta; mismo almacén de configuración de Plataforma que la contingencia RUNT (patrón existente, sin modificarla).
**Manual:** N/A — sin pantalla (la pantalla es 4.2).

---

## HU 4.2 · [FRONTEND] Interruptor y límite de zip en la configuración de Plataforma
**Capa:** FRONTEND. **SP:** 3. **Dependencias:** 4.1.

**Como** Super Admin **quiero** ver y cambiar el interruptor y el límite de zip en la configuración de Plataforma **para** controlar la carga masiva.

**AC**
```gherkin
Escenario: Ubicación
  Dado un Super Admin en Plataforma › Configuración
  Entonces ve «Lectura OCR en la carga masiva» junto a la contingencia del proveedor RUNT, encendido por defecto

Escenario: Texto de ayuda
  Entonces encendido dice que cada archivo se valida y se extraen sus datos; apagado dice que se carga sin OCR y el tipo sale del nombre o del selector; ambos aclaran que no cambia el OCR dentro del trámite

Escenario: Cambiar con motivo
  Cuando lo apaga
  Entonces se pide un motivo obligatorio en un diálogo, se guarda, se confirma con mensaje claro y el texto se actualiza

Escenario: Límite de zip
  Entonces junto al interruptor veo «Tamaño máximo del zip» con 200 MB por defecto, editable con motivo y con mensaje claro si el valor está fuera de rango

Escenario: Error al guardar
  Dado un fallo de red
  Entonces el interruptor vuelve a su valor anterior con mensaje claro

Escenario: Otros perfiles
  Entonces el interruptor y el límite no aparecen para ningún otro perfil

Escenario: Accesibilidad
  Entonces es un control de rol "switch" con etiqueta, operable con teclado, foco visible y área táctil de 44 px
```
**NFR:** WCAG AA; sin tocar el control de contingencia RUNT.
**Manual:** `flit-manual-updater` (artículo de configuración de Plataforma).
