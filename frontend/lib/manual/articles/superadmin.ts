import type { ManualArticle } from "../types";

/**
 * HU-H (Fase 3) — sección «Super Admin» (equipo FLIT). Documenta las consolas globales agrupadas
 * por tema; cada artículo cubre varias entradas del dock «Administradores». Fuentes: títulos y
 * subtítulos reales de `app/admin/**`, `components/admin/**`, `RbacAdmin.tsx`, `Auditoria.tsx`,
 * módulos ICT/Log QX y ADR-0059 (procesos periódicos).
 */
export const SUPERADMIN_ARTICLES: ManualArticle[] = [
  {
    slug: "4-superadmin/1-companias-y-organismos",
    title: "Compañías, organismos de tránsito y causales",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "companias",
      "crear compania",
      "codigo de compania",
      "consecutivo comp",
      "administracion de companias",
      "organismos de transito",
      "activar organismo",
      "codigo integrador",
      "divipol",
      "causales de rechazo",
      "concesion",
      "marca blanca",
      "tipo de compania",
      "guardar todo",
      "ficha de compania",
      "incluir ot",
      "cabeza de red",
      "panel de hijas",
      "dominio marca blanca",
      "hub del organismo",
      "revocatorias organismo",
    ],
    summary:
      "Alta y ciclo de vida de compañías y organismos, la ficha completa de cada compañía, entrada al hub OT y catálogo de causales de rechazo.",
    blocks: [
      {
        id: "companias",
        title: "1. Compañías",
        paragraphs: [
          "Administradores → Compañías. Catálogo de compañías B2B con filtros, estado y el toggle «incluir OT» para ver también los organismos de tránsito en el mismo listado. La primera columna, «Código», muestra el consecutivo de cada compañía (COMP-0001, COMP-0002…); las compañías que ya existían recibieron el suyo según su antigüedad. «Crear compañía»: razón social, NIT, tipo de compañía (normal, Concesión o Marca Blanca) y, para Marca Blanca, dominio propio. El código no se escribe: el sistema asigna el siguiente consecutivo (COMP-0001, COMP-0002…) al guardar. «Activar / Desactivar» cambia el estado con confirmación; una compañía de tipo de sistema no se edita desde aquí.",
          "Abrir una fila lleva a la ficha completa de la compañía, con 8 pestañas:",
        ],
        bullets: [
          "Productos: enciende o apaga los productos de la suite para la compañía (Trámites, Comparendos, Diagnóstico). El cambio se aplica al instante, sin «Guardar todo», y queda en el historial. Cada producto muestra su estado escrito: Encendido, Apagado o Próximamente.",
          "Trámites: familias habilitadas (Matrículas, Traspaso, Otros), cada una en un acordeón con un resumen («Sin restricciones» o «N restricciones activas») y con el estado de cada opción escrito junto a su switch (por ejemplo Permitido o Bloqueado), más la lista blanca de trámites permitidos. Debajo, la sección «Improntas» tiene el interruptor «Generación de improntas» (visible solo para el Super Admin), con el estado escrito junto a él: Habilitada o Deshabilitada. Si lo desactivas, el asistente no genera la impronta automáticamente y el radicador la carga a mano; solo aplica a trámites nuevos. Se guarda con «Guardar todo».",
          "Configuración Empresa: cinco bloques con un índice de acceso rápido arriba. «Firma y documentos» (firma precargada desde el baúl y módulo de Resoluciones), «Notificaciones» (enrutamiento, avisos al aprobar o rechazar y sus destinatarios), «Cobro y recaudo» (métodos de recaudo), «Consultas y fuentes» (validar SOAT ante RUNT, fuente de comparendos, proveedores de consulta y de avalúo; el tiempo de espera de contingencia está en «Opciones avanzadas») y «Organismos de tránsito», con los bloqueos y restricciones que aplica cada uno. Las opciones elegidas se marcan en verde y la de Fasecolda aparece como obligatoria. El buscador de esa tabla (por nombre o código, con o sin tildes) recorre todos los organismos, no solo la página que estás viendo.",
          "Documentos: parámetros documentales de la gestora, en una tabla con cada tipo de documento y su estado (Obligatorio, Opcional u Oculto). «Agregar parámetro» o el ícono de editar abren la ventana para elegir el documento y su estado.",
          "Representantes legales: buscador por nombre o documento, un resumen de cuántos representantes no tienen firma ni identidad y paginación con «Filas por página».",
          "Mandatarios: el mismo formulario que ve el Administrador de la compañía, con modelo (Persona natural, Persona jurídica o Formato en blanco), forma de firma y vigencia. La lista muestra el modelo y la etiqueta de vigencia (Vigente, Por vencer, Vencido, Inactivo, Aún no vigente; guion en Persona jurídica y Formato en blanco). Tiene buscador por nombre o documento y las acciones de cada fila son íconos (editar, dar de baja o reactivar, eliminar) con su nombre al pasar el mouse. Ver el artículo «Representantes legales y mandatarios» de Administrador de compañía.",
          "Usuarios: usuarios de la compañía con buscador y filtros por perfil, rol y estado, e «Invitar usuario».",
          "Historial de Cambios: quién cambió qué y cuándo, con el campo en lenguaje claro y el valor anterior y el nuevo como etiquetas. «Ver detalle» abre los valores extensos. Los filtros (fechas, tipo de cambio y texto) se aplican a la página cargada.",
        ],
        callouts: [
          {
            variant: "info",
            text: "«Guardar todo» no aplica los cambios de una vez: primero abre un resumen con el detalle de todo lo que vas a modificar, y solo al confirmarlo los guarda.",
          },
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-companias.png",
            alt: "Administración de compañías con el toggle de incluir organismos, los filtros de búsqueda y el listado con NIT, razón social, tipo y estado",
            caption: "Administración de compañías: el punto de entrada a la ficha de cada tenant.",
          },
        ],
      },
      {
        id: "companias-red",
        title: "2. Cabezas de red",
        paragraphs: [
          "Si la compañía es cabeza de red (Concesión o Marca Blanca), su ficha suma el panel de hijas: agregar un cliente a la red, activar o inactivar una hija e invitar usuarios para que la administren.",
          "Si además es Marca Blanca, configura la marca y el dominio propio de la red: registrar el dominio, cambiarlo, retirarlo y comprobarlo (validación de propiedad). Estas cuatro acciones son exclusivas del Super Admin; el Administrador de la cabeza de red solo las ve en modo lectura.",
        ],
      },
      {
        id: "organismos",
        title: "3. Tránsito → Organismos",
        paragraphs: [
          "Catálogo de organismos de tránsito con código DIVIPOL, código integrador y departamento; filtra por estado, departamento o integrador. «Activar organismo de tránsito» crea su inquilino (con su código consecutivo COMP-XXXX, asignado por el sistema) y lo deja operable; desde la fila entras a su hub, con 10 pestañas: Trámites (bandeja de decisión), Reglas, Documentos (prelación y etiquetas), Requisitos, Usuarios, Reportes, Mandatos, Validar impronta, Revocatorias (decidir las solicitudes que llegan del gestor) y Configuración (modo Quipux, ventana de revocatoria, feature flags).",
        ],
        callouts: [
          {
            variant: "info",
            text: "Un organismo sin código integrador cargado no puede radicar en la secretaría por Quipux; el aviso aparece en su fila.",
          },
          {
            variant: "info",
            text: "La pestaña de webhooks del organismo es legado: solo se abre por URL directa (no tiene entrada en el hub).",
          },
        ],
      },
      {
        id: "causales",
        title: "4. Tránsito → Causales de rechazo",
        paragraphs: [
          "Catálogo de causales que el organismo marca al rechazar («¿Qué falló?»). Cada causal tiene código, descripción y familia (matrícula inicial o traspaso: no son intercambiables). Se crean, editan y activan o desactivan; una causal inactiva deja de ofrecerse sin borrar el historial.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-causales.png",
            alt: "Consola de causales de rechazo con las familias de matrícula inicial y traspaso",
            caption: "Causales de rechazo: lo que el organismo elige al rechazar un trámite.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/2-documental-e-improntas",
    title: "Gestión documental e improntas",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "gestion documental",
      "catalogo de documentos",
      "configuracion documental",
      "overrides ot",
      "matriz resuelta",
      "improntas",
      "certificado de improntas",
      "generar impronta",
      "historial de improntas",
    ],
    summary:
      "El catálogo de documentos y su configuración por tipo de trámite, y la generación del Certificado de Improntas Digitales.",
    blocks: [
      {
        id: "documental",
        title: "1. Documental",
        paragraphs: [
          "Administradores → Documental. Administra el catálogo de tipos de documento (nombre, formatos admitidos: PDF, JPG, PNG, WEBP). Puedes crear tipos nuevos y eliminar los que ya no uses; si un tipo está en uso en algún trámite, la eliminación se bloquea con un aviso, para no dejar huecos en trámites existentes.",
          "Por tipo de trámite, la configuración documental tiene tres vistas: Documentos (lo que exige el catálogo), Overrides OT (lo que cada organismo añade o quita) y Matriz resuelta (lo que efectivamente verá el gestor, ya combinado, por organismo). Es la fuente de los requisitos que el asistente muestra en el paso de adjuntos.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-documental.png",
            alt: "Consola de gestión documental con el catálogo de tipos de documento y sus formatos admitidos",
            caption: "Documental: el catálogo del que salen los requisitos de cada trámite.",
          },
        ],
      },
      {
        id: "improntas",
        title: "2. Improntas",
        paragraphs: [
          "Generación de improntas: emite el Certificado de Improntas Digitales del vehículo (Res. 17145/2023 Mintransporte) y descárgalo. Historial de improntas: consulta las generadas para tu inquilino, filtrables por placa y rango de fechas. La firma digital de cada impronta la verifica el organismo desde su pestaña «Validar impronta».",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-improntas.png",
            alt: "Consola de generación de improntas con los datos del vehículo y la organización solicitante",
            caption: "Improntas: generar el certificado y consultar el historial.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/3-plataforma",
    title: "Plataforma: tipos de trámite, mandatos, FUR, notificaciones, Confirmación RUNT, banners y contingencia RUNT",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "plataforma",
      "tipos de tramite",
      "capacidades",
      "recorrido",
      "familia",
      "identidad del tipo",
      "alta de tramite",
      "retirar tipo de tramite",
      "mandatos plantilla",
      "contrato de mandato",
      "fur simulador",
      "notificaciones",
      "plantillas de correo",
      "buzon de pruebas",
      "envio de prueba",
      "confirmacion runt",
      "banners",
      "carrusel",
      "contingencia runt",
      "cambio de proveedor",
      "proveedor caido",
      "kyverum",
      "verifik",
    ],
    summary: "Parametrización global que define qué trámites existen, cómo se recorren y cómo se comunica la plataforma.",
    blocks: [
      {
        id: "tipos",
        title: "1. Tipos de trámite",
        paragraphs: [
          "Catálogo de trámites y su parametrización: qué recorrido sigue cada uno, qué exige y qué documentos pide. «Nuevo tipo de trámite» da de alta uno; cada tipo tiene 4 pestañas:",
        ],
        bullets: [
          "Identidad: familia (MATRÍCULAS, TRASPASO, OTROS), código, nombre, el copy que ve el gestor al elegirlo y el interruptor operable / no operable (no operable = no aparece en el selector).",
          "Capacidades: captura de actores (y si la parte compradora admite varias personas), consulta del vehículo, datos comerciales, identidad («las partes validan identidad antes de radicar»), checklist de documentos, firma y FUR («el expediente se firma antes de radicarse»), decisión de prenda (puerta que bloquea o no) y generación de impronta.",
          "Recorrido: el orden de pasos del asistente para ese tipo.",
          "Documentos: qué exige el tipo; el detalle vive en Documental.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "«Retirar» un tipo de trámite lo saca del selector del gestor de inmediato, pero no borra el historial de los trámites que ya lo usaron; pídelo con confirmación explícita.",
          },
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-tipos-tramite.png",
            alt: "Catálogo de tipos de trámite con sus familias y el acceso a las pestañas de parametrización",
            caption: "Tipos de trámite: el catálogo que define qué puede radicar cada compañía.",
          },
        ],
      },
      {
        id: "mandatos",
        title: "2. Mandatos",
        paragraphs: [
          "La pantalla se organiza en tres pestañas: «Formatos de contrato», «Configuración por organismo» y «Simulador». En las tablas, cada fila agrupa sus opciones en un único botón «Acciones». Plantillas de Contrato Privado de Mandato por organismo. «Configurar mandato» fija la redacción que aplica el OT (plantilla, mandatario institucional / unión temporal, NIT, ciudad de cámara, sigla). «Configurar mandatario» define por compañía el tipo de mandato y el mandatario por defecto. El tipo dice quién ocupa el bloque del mandatario en el contrato: Mandatario de la compañía (firma el mandatario que la compañía registró, sea persona natural o jurídica; es el tipo por defecto), Institucional (organismo) (el organismo o su unión temporal actúa como mandatario) o Abierto (sin mandatario) (nombre, documento y firma quedan en blanco para llenarse a mano). La columna «Tipo de mandato» tiene una ayuda con esta explicación. En la tabla de organismos, la columna «Tipos por compañía» muestra Mandatario de la compañía (el tipo de un organismo nuevo y de toda compañía sin regla propia) y, si las hay, cuántas compañías están en Institucional o Abierto. En «Configurar mandatario», la tabla de compañías muestra la columna «Tipo de mandato» (Persona natural, Persona jurídica o Mandato abierto); una compañía sin regla propia aparece como Persona natural con la marca «Default». En Plataforma puedes cambiar el tipo de una compañía con el lápiz de su fila: Persona jurídica pide el nombre de la entidad (con NIT, ciudad de cámara y sigla opcionales), y Mandato abierto pide confirmación porque la compañía dejará de exigir firma de mandatario en ese organismo. En la sección «Formatos de contrato» una tabla lista cada formato con su nombre, tipo de mandato, versión vigente y fecha de la última edición (con paginación y «Filas por página»); no se pueden crear ni eliminar formatos. El lápiz de cada fila abre el editor: cambia el nombre y el tipo de mandato (el tipo es el valor por defecto del formato; la regla por compañía y organismo sigue mandando) y edita el texto de la plantilla con los botones de variables permitidas (por ejemplo {{placa}} o {{mandante_nombre}}). «Vista previa» abre un PDF de muestra del borrador sin publicarlo; si el texto usa una variable que no existe, se muestra la lista de variables inválidas y no se guarda. «Publicar» pide confirmación: el cambio aplica a los trámites nuevos, los contratos ya emitidos no cambian y requiere validación del PO y de jurídico. El historial muestra número, autor y fecha de cada versión y deja ver el texto de una anterior, sin restaurarla. Si un formato tiene la plantilla editada, su menú «Acciones» ofrece «Restablecer formato»: tras confirmar, el formato vuelve al texto original de FLIT para los mandatos que se generen desde ahora (la versión vigente pasa a «De fábrica»); el nombre, el tipo y el historial de versiones se conservan y los mandatos ya generados no cambian. La Automática no lo ofrece porque usa la plantilla de cada organismo. Si otra persona editó el mismo formato verás un aviso, la fila se recarga y tu texto se conserva. Esta sección solo la ve el Super Admin; el Admin OT y el Admin de Compañía no tienen la entrada de menú y la URL directa muestra acceso denegado. Si otra persona modificó la regla mientras editabas, verás un aviso, la fila se recarga con el tipo actual y no pierdes lo escrito. «Volver al default» devuelve la compañía a Persona natural (Default). La lista de redacciones del selector (y las tarjetas «Formatos de contrato») sale del catálogo del sistema y muestra el nombre vigente de cada formato; si la lista no carga verás un aviso con «Reintentar» y no se ofrecen opciones, y si un organismo guarda un formato que ya no existe se muestra su código sin romper la pantalla. Al cambiar la redacción en el selector, los campos de la entidad (nombre, NIT, ciudad de cámara y sigla) aparecen o se ocultan al instante, según la redacción elegida; el nombre es obligatorio cuando se muestran. El tipo por defecto de un organismo nuevo es Persona natural. En «Configuración por organismo», «Restablecer default» abre una confirmación que lista lo que se perderá (la redacción elegida, el mandatario general del OT y la plantilla propia, solo los que existan) y aclara que las reglas por compañía no se eliminan. Incluye simulador del contrato.",
        ],
      },
      {
        id: "fur-notif",
        title: "3. FUR, Notificaciones y Configuración de IA",
        paragraphs: [
          "FUR: simula cómo se construye el Formulario Único de Registro con datos sintéticos, para validar plantillas sin un trámite real.",
          "Notificaciones: banco de plantillas de correo por canal y compañía (lectura), con vista previa que respeta el tema de la red (marca blanca en Marca Blanca). Antes de mandar una prueba, configura el buzón de pruebas (un correo propio para recibirlas); sin él, el botón de envío de prueba te pide configurarlo primero. Con el buzón listo, «Enviar prueba» manda el correo real a esa bandeja para revisar Seguridad, Trámites o Analítica antes de que lo reciba un cliente.",
          "Configuración de IA: define por herramienta (OCR y DR. FLIT) el proveedor activo y el orden de prioridad entre Anthropic, OpenAI, Kimi y DeepSeek. Solo ves si la API key está configurada en el entorno y una máscara; nunca el secreto. Puedes activar un proveedor con confirmación, guardar prioridad y opciones, revisar el historial de cambios y marcar como leídas las alertas de failover automático. Esta sección solo la ve el Super Admin.",
        ],
      },
      {
        id: "runt-banners",
        title: "4. Confirmación RUNT y Banners",
        paragraphs: [
          "Confirmación RUNT: consulta periódica al RUNT para confirmar que los trámites aprobados en FLIT quedaron registrados. Pestaña Configuración (global, permiso de administrar) y pestaña Historial (corridas e intentos por trámite: qué se consultó, qué respondió el RUNT y por qué se marcó SÍ o NO).",
          "Banners: configura y programa el contenido del carrusel informativo que ven los usuarios, sin intervención técnica.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-banners.png",
            alt: "Consola de banners promocionales con la programación del carrusel del dashboard",
            caption: "Banners: lo que rota en el carrusel del Inicio de todos los usuarios.",
          },
        ],
      },
      {
        id: "contingencia-runt",
        title: "5. Contingencia de proveedor RUNT",
        paragraphs: [
          "Úsala cuando uno de los proveedores que consultan el RUNT (Kyverum o Verifik) está caído. En un solo paso mandas las consultas al otro proveedor para todas las compañías, sin cambiar la configuración de ninguna. La encuentras en Administradores > Plataforma > Contingencia RUNT. Solo la ve el Super Admin.",
          "La tabla tiene tres filas: Vehículo por VIN, Vehículo por placa y Conductor. Cada una muestra su estado («Sin contingencia» o el proveedor elegido), quién hizo el último cambio, cuándo y el motivo.",
          "Paso 1. En la fila del tipo de consulta afectado, abre «Acciones» y elige «Editar».",
          "Paso 2. Elige el proveedor que debe atender mientras dura la caída. Para volver a la normalidad, elige «Sin contingencia».",
          "Paso 3. Escribe el motivo, por ejemplo «Kyverum no responde desde las 9:10». Es obligatorio y no debe incluir datos personales.",
          "Paso 4. Pulsa «Guardar» y confirma. Las consultas nuevas usan el cambio en menos de un minuto.",
        ],
        bullets: [
          "Aplica a las consultas RUNT de vehículo y conductor que hacen Trámites, el portal Persona Natural y la integración ICT. Comparendos, RNMC, RUES, avalúos, validación de identidad y Diagnóstico no cambian.",
          "El proveedor elegido se consulta primero. Si también falla, la consulta sigue con el proveedor que tenía configurado cada compañía.",
          "Al apagar la contingencia, cada compañía vuelve sola a su configuración: no hay que tocar ninguna.",
          "Una consulta que ya estaba guardada se reutiliza igual; el cambio solo afecta las consultas nuevas.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Las compañías no ven la contingencia: su pantalla «Proveedores de consulta RUNT» y su historial de cambios siguen iguales, y el resultado de la consulta muestra «RUNT» como origen. El cambio queda solo en la auditoría de Plataforma.",
          },
          {
            variant: "warning",
            text: "Si el servicio de consultas no responde, verás el mensaje «El servicio de consultas no responde. Intenta de nuevo en unos minutos.» y nada cambia. Usa «Reintentar».",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/4-integraciones-y-procesos",
    title: "Integraciones (Quipux, ICT, Log QX), procesos periódicos y migración",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "quipux",
      "integracion quipux",
      "interruptor maestro",
      "log qx",
      "ict",
      "log ict",
      "alertas ict",
      "trazabilidad ict",
      "reportes ict",
      "novedades",
      "atascados",
      "webhooks ict",
      "procesos periodicos",
      "jobs",
      "cadencia",
      "migracion v1",
      "sistema anterior",
      "un tramite",
      "carga masiva migracion",
    ],
    summary: "Cómo se observan y se configuran las integraciones con secretarías y terceros, los procesos automáticos y la migración desde FLIT 1.",
    blocks: [
      {
        id: "quipux",
        title: "1. Quipux y Log QX",
        paragraphs: [
          "Integración Quipux: un interruptor maestro prende o apaga toda la radicación automática; puedes guardar la configuración incompleta, pero mientras falten campos obligatorios los procesos no radicarán. Debajo del interruptor: la conexión (URLs de login, registro de documento y validación de estado, usuario y contraseña, código de consumidor), el almacenamiento S3 donde se publica el PDF consolidado que Quipux lee (bucket, prefijo, región y credenciales AWS), la entidad que radica (tipo y número de documento de FLIT ante la secretaría) y la cadencia y límites de los workers (intervalos de registro y consulta, tamaño de lote, máximo de intentos y de consultas, timeout).",
          "Log QX (píldora Integraciones): bandeja de trámites con integración Quipux, filtrable por estado, fecha, placa o documento; abre cualquiera para ver la trazabilidad completa de sus envíos. Requiere el permiso de lectura de Log QX.",
          "En el listado de Trámites, la columna «Marcas» muestra en qué va cada trámite de Quipux («QX · En cola», «QX · Radicado» o «QX · Falló»); un clic en la etiqueta abre la trazabilidad de su envío en el Log QX (o la bandeja filtrada si aún no tiene envío). «QX · Falló» solo aparece mientras el trámite sigue en Preparado: es la señal de que hay que revisarlo y reintentarlo desde la consola de Quipux.",
        ],
      },
      {
        id: "ict",
        title: "2. ICT (Integración con Terceros)",
        paragraphs: [],
        bullets: [
          "Log ICT: dos pestañas, Logs (peticiones ya enmascaradas por autenticación, transacción, webhook o fuente externa) y Alertas ICT (métricas y eventos de la integración).",
          "Trazabilidad ICT: qué pasó con cada trámite que entró por la integración; busca por número, placa o VIN y abre su recorrido completo.",
          "Reportes ICT: 5 pestañas — Novedades, Atascados, Jobs (rendimiento por proceso, solo Super Admin), Webhooks y Consultas (con envío programado).",
        ],
      },
      {
        id: "jobs",
        title: "3. Procesos periódicos",
        paragraphs: [
          "Catálogo unificado de los procesos automáticos de la plataforma, filtrable por Todos / ICT / Quipux: estado de cada uno y su cadencia, configurada una sola vez por módulo. Cadencia ICT: ventana horaria (Bogotá), intervalos, lotes y concurrencia; los cambios aplican en el siguiente ciclo, sin reinicio.",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-jobs.png",
            alt: "Catálogo de procesos periódicos con el filtro por módulo y la cadencia de cada job",
            caption: "Procesos periódicos: los automatismos de la plataforma y su cadencia.",
          },
        ],
      },
      {
        id: "migracion",
        title: "4. Migración V1 → V2",
        paragraphs: [
          "Trae trámites del sistema anterior en dos pestañas: «Un trámite» (uno por uno) y «Carga masiva» (con reporte de resultado por fila). Reintentar es seguro: un trámite ya migrado no se duplica.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Esta consola se abre con el enlace directo /admin/migracion: es deliberadamente invisible, sin entrada en el dock ni en ningún menú, porque es una herramienta temporal de una migración concreta.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/5-rbac-y-auditoria",
    title: "RBAC, usuarios y auditoría",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "editar nombre del rol",
      "renombrar rol",
      "usuario ya creado",
      "correo duplicado",
      "rbac",
      "roles",
      "permisos",
      "modulos",
      "modulos y permisos",
      "roles del sistema",
      "roles de compania",
      "roles de organismo",
      "auditoria",
      "rastro",
      "seguridad",
      "usuarios flit",
      "perfil flit",
      "usuarios eliminados",
      "restaurar usuario",
      "eliminar usuario",
      "permisos por modulo",
      "permisos individuales",
      "heredado del rol",
      "auditoria de permisos",
    ],
    summary: "Cómo se definen módulos, permisos y roles, quién los recibe y dónde queda el rastro.",
    blocks: [
      {
        id: "rbac",
        title: "1. RBAC Admin",
        paragraphs: [
          "Gestiona módulos, permisos y roles del sistema, en 2 pestañas: Módulos y Permisos (las entradas navegables del sistema, con sus acciones) y Roles del sistema (que agrupan permisos y se separan en dos sub-pestañas: «Compañía» y «Organismo de Tránsito»). En cada fila, el botón «Acciones» reúne lo que puedes hacer: en un módulo, «Agregar permiso», desactivarlo o activarlo y eliminarlo; en un rol, «Editar permisos», desactivarlo o activarlo y eliminarlo (un rol de sistema no se puede eliminar). El dock de cada usuario se filtra por los módulos accesibles de su rol; la API vuelve a validar cada permiso.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Quitar un permiso a un rol afecta de inmediato a todos sus usuarios. El Super Admin no pasa por RBAC: tiene bypass total.",
          },
          {
            variant: "info",
            text: "El editor de un rol es una sola lista, en este orden: «Datos del rol» (solo al crear: tipo de entidad, nombre y descripción), «Módulos» y «Tipos de servicio». No se escribe ningún código: la plataforma asigna uno interno a partir del nombre. «Crear rol» y «Guardar permisos» guardan todo. Al editar un rol personalizado, el cuadro «Editar rol» también trae el campo «Nombre del rol»: corriges el nombre y los permisos y se guardan juntos (el nombre no puede quedar vacío; el de un rol de sistema no se puede cambiar); si falta el nombre, ves el aviso debajo del campo y el cursor queda allí. Sin tipos de servicio en el catálogo solo ves la lista de módulos.",
          },
          {
            variant: "info",
            text: "En «Tipos de servicio», «Trámites: Matrículas», «Trámites: Traspasos» y «Trámites: Otros trámites» muestran cada uno el par «Ver» / «Crear». «Crear» aparece deshabilitado mientras «Ver» esté sin marcar y, si desmarcas «Ver», «Crear» se desmarca también. Si el sistema devuelve «Para habilitar «Crear» primero debe estar habilitado «Ver» en ese tipo de servicio.», marca «Ver» y guarda de nuevo.",
          },
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-rbac.png",
            alt: "Consola RBAC con las pestañas de módulos y permisos y de roles del sistema",
            caption: "RBAC: quién puede ver y hacer qué, por rol.",
          },
        ],
      },
      {
        id: "usuarios",
        title: "2. Usuarios",
        paragraphs: [
          "El módulo Usuarios para el Super Admin es global: eliges el destino de la invitación (compañía, organismo o perfil FLIT interno) y los roles que aplican a ese destino. Al invitar desde la pestaña Usuarios del hub de un organismo, el rol es obligatorio: no hay rol por defecto y, hasta que lo eliges, «Enviar invitación» queda deshabilitado (incluido el primer Administrador OT). Un perfil FLIT no pertenece a una compañía ni a un organismo y admite un solo rol.",
          "Cada correo corresponde a un solo usuario en toda la plataforma, sin importar la compañía ni las mayúsculas (Juan@empresa.com y juan@empresa.com son el mismo). El correo se guarda siempre en minúsculas. Si ya existe un usuario con ese correo, o ya hay una invitación pendiente para él en cualquier compañía, la invitación no se crea, ves «El usuario ya se encuentra previamente creado» y el campo de correo queda marcado en rojo; corrige el correo para continuar.",
          "«Eliminar usuario» es un borrado lógico: el usuario sale del listado activo y pierde el acceso, pero queda visible en la pestaña Eliminados, donde «Restaurar» lo devuelve a activo con sus roles previos. Cada usuario tiene además su propio historial de auditoría: quién lo invitó, qué roles cambiaron y cuándo.",
          "Las acciones de cada usuario (historial, permisos por módulo, editar, restablecer contraseña, suspender, desactivar y eliminar) están en el botón «Acciones» de su fila; las que quitan acceso van al final. Reenviar o reactivar una invitación sigue siendo el ícono de la fila.",
          "Permisos por módulo: en la fila del usuario abre «Acciones» y elige «Permisos por módulo»; ves cada módulo y cada acción con su origen: «Heredado del rol» (lo que dicta su rol), «Individual» (un permiso que se le dio o quitó solo a él) o «Parcial» (módulo con acciones de ambos orígenes). Puedes habilitar o denegar un módulo completo o una acción, y «Volver al rol» deja el permiso como lo dicta el rol. Cada permiso individual dice quién lo otorgó y cuándo. Solo aparecen los permisos que la plataforma ya exige. La ficha es una sola lista: primero «Módulos» y después «Tipos de servicio» (si la persona no tiene tipos de servicio, solo ves la lista). Ver y Crear por tipo de servicio: en «Tipos de servicio», «Trámites: Matrículas», «Trámites: Traspasos» y «Trámites: Otros trámites» tienen cada uno un par «Ver» / «Crear». «Crear» solo se puede habilitar si «Ver» está habilitado, y al apagar «Ver» también se apaga «Crear». Cada interruptor muestra si viene «Heredado del rol» o es «Individual»; «Crear» queda deshabilitado mientras el «Ver» de la persona (heredado o individual) esté inactivo, y si «Volver al rol» deja a la persona sin «Ver», su «Crear» individual también se retira. Los permisos que un administrador de la compañía o del organismo no podría otorgar llevan la etiqueta «Solo SA» con un candado: son exclusivos del Super Admin. Al habilitar el permiso de revelar datos personales aparece un aviso de la Ley 1581 de 2012: solo se guarda si marcas «Confirmo» y pulsas «Otorgar»; si cancelas, no cambia nada, y la confirmación queda en la auditoría. Ese permiso no se otorga con «Habilitar módulo»; se hace uno a uno. Tras cada cambio guardado ves un aviso verde que te dice cuándo entra en vigor (la próxima vez que la persona inicie sesión, como máximo 15 minutos); si algo falla, ves un aviso de error. Si el usuario es Super Admin, o su invitación sigue pendiente, la sección no permite cambios y te explica por qué.",
          "Cambio de rol con permisos individuales: al cambiar el rol de un usuario desde «Editar» (en Usuarios, en la ficha de la compañía o en el hub del organismo), si tiene permisos individuales de ese producto el sistema te avisa cuántos se eliminarán y el rol solo cambia si confirmas con «Cambiar rol». Los permisos individuales de otros productos se conservan. «Mantener rol actual» cancela el cambio sin tocar nada. Un cambio de permiso individual entra en vigor en el siguiente refresco de la sesión, como máximo 15 minutos. «Restablecer contraseña» y «Validaciones de identidad (administración)» se configuran en el rol Administrador de Compañía (producto plataforma), no en un rol de Trámites. El Administrador de Compañía siempre puede administrar Trámites.",
        ],
      },
      {
        id: "auditoria",
        title: "3. Auditoría",
        paragraphs: [
          "Rastro global de operaciones administrativas y de seguridad: usuarios, roles, permisos y autenticación, además del módulo Trámites (creación, aceptación de términos, accesos de red) y el módulo Mandatarios (baja, reactivación, eliminación, retiro del default y reasignación de trámites). Filtra por módulo, actor, entidad y fecha. Es de solo lectura y no se puede alterar (append-only).",
          "Auditoría de permisos individuales: en Usuarios, la pestaña «Auditoría de permisos» lista cada cambio de permisos por usuario con su fecha y hora (DD/MM/AAAA HH:mm), el administrador que lo hizo, el usuario afectado, la compañía, el permiso, la acción (otorgó, denegó, volvió al rol) y el valor antes y después; los intentos rechazados quedan registrados con su motivo. Filtra por usuario, compañía y administrador; si ningún registro coincide, la tabla te lo avisa. La lista se pagina con «Filas por página».",
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/6-dr-flit-global",
    title: "DR. FLIT para el equipo FLIT",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "dr flit superadmin",
      "buscar en todas las companias",
      "soporte interno",
      "asistente global",
      "casos de soporte",
      "tablero de soporte",
      "tope de mensajes",
    ],
    summary:
      "Qué cambia en el asistente cuando quien pregunta es Super Admin: alcance global, enlace directo a los casos y operación del chat con IA.",
    blocks: [
      {
        id: "alcance",
        title: "1. Búsqueda global",
        paragraphs: [
          "Como Super Admin, DR. FLIT busca en todas las compañías: por placa, VIN, radicado o cliente. Cada tarjeta muestra la compañía dueña del trámite para que sepas dónde estás mirando. El historial por placa también es global.",
        ],
      },
      {
        id: "ayuda",
        title: "2. Ayuda con inteligencia artificial",
        paragraphs: [
          "El chat responde en lenguaje natural con base en toda la documentación (Gestor, Organismo, Administración de compañía y Super Admin), citando los artículos usados. Sirve para responder por un cliente: escribe la duda tal como te la plantearon y abre el artículo que corresponde a su perfil.",
          "Aplican las mismas reglas que a todos: autorización de tratamiento de datos la primera vez, tope diario de mensajes con aviso previo, y respuesta del buscador del manual cuando la inteligencia artificial no está disponible.",
        ],
      },
      {
        id: "casos",
        title: "3. Casos de soporte: qué ve el equipo FLIT",
        paragraphs: [
          "Los casos radicados desde el chat llegan al tablero de soporte del equipo FLIT con la descripción, el resultado esperado, la frecuencia, la prioridad y los adjuntos del usuario, listos para triage. A los usuarios se les confirma solo el número de caso; como Super Admin, tú además ves el enlace directo al caso en el tablero.",
        ],
        callouts: [
          {
            variant: "info",
            text: "El tope diario de mensajes del chat y el modelo de inteligencia artificial se configuran por ambiente desde la operación de la plataforma; si el equipo necesita ajustarlos, es un cambio de configuración, no de código.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/9-validaciones-manuales",
    title: "Validación de identidad manual",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "capturas de identidad",
      "foto del rostro",
      "anverso reverso",
      "capturas del proveedor",
      "validaciones manuales",
      "validacion manual",
      "identidad manual",
      "flujo manual",
      "activar flujo manual",
      "hacer validación manual",
      "regenerar enlace",
      "copiar enlace",
      "enlace de captura",
      "enlace vencido",
      "correo no salio",
      "aprobar identidad",
      "rechazar identidad",
      "esperando captura",
      "pendiente de revision",
      "quien aprobo",
      "aprobada por",
      "actualizar desde kyverum",
      "id de verify cancelado",
      "recuperar aprobacion",
      "documentos sin firma",
    ],
    summary:
      "Cuándo usar la validación manual, cómo activarla, cómo regenerar el enlace para el cliente y cómo aprobar o rechazar cada caso.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es y cuándo usarla",
        paragraphs: [
          "La validación manual es la alternativa cuando la persona no logra validar su identidad por el camino normal. La persona toma sus fotos y su firma desde un enlace, y tú decides si aprueba o no. Solo el Super Admin puede activarla y resolverla.",
          "Se activa sobre cualquier validación que no esté aprobada y vigente. Al activarla, la validación en curso deja de contar para FLIT y la persona recibe un enlace nuevo por correo, vigente 30 días. FLIT guarda el ID de la validación que estaba en curso con el proveedor por si la persona la termina igual (ver «Aprobación del proveedor después de activar el manual»).",
        ],
      },
      {
        id: "activar",
        title: "2. Activar el flujo manual",
        paragraphs: [],
        bullets: [
          "Paso 1: entra a Validaciones y abre el detalle de la validación.",
          "Paso 2: en la pestaña «Resumen», pulsa «Hacer validación manual» y confirma.",
          "Paso 3: el caso aparece en la pestaña «Validaciones manuales» con el estado «Esperando captura».",
        ],
      },
      {
        id: "enlace",
        title: "3. Regenerar el enlace",
        paragraphs: [
          "El enlace de captura llega a la persona por correo y no se muestra ni se copia en pantalla. Si no llegó o venció, regéneralo desde el detalle.",
        ],
        bullets: [
          "Paso 1: en la pestaña «Validaciones manuales», abre «Acciones» → «Ver detalle» de la persona.",
          "Paso 2: pulsa «Regenerar enlace». Se crea un enlace nuevo, se envía por correo y el anterior queda sin servicio.",
        ],
      },
      {
        id: "revisar",
        title: "4. Revisar y decidir",
        paragraphs: [
          "Cuando la persona envía sus fotos y su firma, el caso pasa a «Pendiente de revisión». Abre el detalle desde la fila para ver las imágenes y decidir.",
        ],
        bullets: [
          "Aprobar: la identidad queda aprobada por 30 días y el estado cambia a «Aprobada manual».",
          "Rechazar: eliges uno de los motivos de la lista. La persona recibe el motivo por correo junto con un enlace nuevo para repetir la captura.",
        ],
      },
      {
        id: "estados",
        title: "5. Estados",
        paragraphs: [],
        bullets: [
          "Esperando captura: la persona aún no envía sus fotos.",
          "Pendiente de revisión: ya envió la captura y falta tu decisión.",
          "Aprobada manual: la aprobaste y la identidad está vigente.",
          "Rechazada: la rechazaste y la persona puede repetir la captura.",
          "Vencida: el plazo terminó sin completarse.",
        ],
      },
      {
        id: "capturas-proveedor",
        title: "6. Capturas de identidad del proveedor",
        paragraphs: [
          "Cuando la validación la hizo el proveedor de identidad, también puedes ver sus capturas: rostro, documento por delante, documento por detrás y firma. Aparecen en «Ver proceso» de Identidad y en el detalle del trámite, con el mismo visor de la revisión manual, solo en validaciones aprobadas. Solo el Super Admin las ve.",
        ],
        bullets: [
          "Las capturas salen del certificado que entrega el proveedor y se guardan junto a los documentos del trámite. Si una validación aprobada aún no las tiene, se completan al abrir su detalle.",
          "Solo se muestran las capturas que llegaron: si el certificado no trae una de ellas, esa no aparece y las demás se ven normal.",
          "Mientras no haya ninguna foto, el recuadro de capturas no se muestra.",
          "Si una imagen no carga, aparece «No se pudo cargar la imagen.» con el botón «Reintentar».",
        ],
      },
      {
        id: "aprobacion-proveedor-tras-manual",
        title: "7. Aprobación del proveedor después de activar el manual",
        paragraphs: [
          "Al activar el flujo manual solo queda la validación manual. FLIT cancela la validación en el proveedor: su enlace deja de servir y no se toma su resultado. Si el proveedor ya la había aprobado, el flujo manual no se activa y se aplica la aprobación; si no responde o está analizando las fotos de la persona, tampoco se activa y debes intentarlo en unos minutos.",
          "No tienes que hacer nada en el panel de Verify. En «Resumen», «Número para buscarla en Verify» muestra la validación anterior, por si soporte la necesita.",
        ],
        bullets: [
          "Paso 1: activa el flujo manual desde el detalle de la persona en Identidad.",
          "Paso 2: confirma. FLIT cancela la validación del proveedor y envía el correo de captura manual.",
          "Para validaciones activadas antes de este cambio, «Actualizar desde Kyverum» sigue tomando la aprobación del proveedor si no se ha enviado la captura manual.",
        ],
      },
      {
        id: "soporte-flit-verify",
        title: "8. Soporte: qué pasó entre FLIT y Verify",
        paragraphs: [
          "En el detalle de la persona, la pestaña «Soporte» muestra qué pasó entre FLIT y Verify. Solo la ve el administrador FLIT. El aviso dice qué está pasando y quién debe actuar; las acciones se hacen desde «Resumen».",
        ],
        bullets: [
          "«Ver paso a paso», abierto desde el inicio, muestra cada momento con su hora, quién habló y si salió bien, está esperando, pide atención o falló. Los intentos repetidos del mismo día se juntan en una sola fila.",
          "«Ver solo problemas» deja a la vista lo que pide atención o falló.",
          "«Detalle técnico», en cada fila, trae los códigos que sirven para escalar el caso.",
          "Para descargar el PDF usa «Descargar PDF», en el tracking de «Resumen».",
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/10-fotos-captura-manual",
    title: "Fotos de la captura manual: cuáles se revisan y qué significa «No verificada»",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "no verificada",
      "foto no verificada",
      "fotos captura manual",
      "validar fotos",
      "continuar sin verificar",
      "lado del documento",
      "revision manual fotos",
    ],
    summary:
      "Qué revisa la página de captura en cada foto, cuándo la persona puede continuar sin verificar y cómo leer el aviso «No verificada» en la revisión.",
    blocks: [
      {
        id: "que-revisa",
        title: "1. Qué se revisa en cada foto",
        paragraphs: [
          "Al tomar cada foto, la página de captura la revisa en el mismo celular de la persona. Para esta revisión, la imagen no se envía a ningún servicio externo.",
        ],
        bullets: [
          "Selfie: debe aparecer un solo rostro dentro del óvalo.",
          "Frente del documento: debe verse un documento con un rostro.",
          "Parte de atrás del documento: debe verse un documento. No se exige leer un código de barras ni un QR.",
          "Prueba de vida: la persona gira la cabeza hacia su derecha y luego hacia su izquierda cuando la página se lo indica, y se toma una foto en cada giro. El giro se mide en el mismo celular.",
          "Pasaporte: se revisa que sea un documento, pero no el lado. La persona toma igual las tres fotos.",
        ],
      },
      {
        id: "repetir",
        title: "2. Si la foto no pasa",
        paragraphs: [
          "La persona ve el motivo y repite la foto. Tras tres fotos rechazadas de un mismo lado, si la siguiente tampoco pasa, puede elegir «Continuar sin verificar». También puede continuar si su celular no logra hacer la revisión. En la prueba de vida, si no se detecta el giro tras tres intentos (cada uno dura unos ocho segundos), aparece el botón «Continuar».",
        ],
      },
      {
        id: "no-verificada",
        title: "3. Qué hacer con una foto «No verificada»",
        paragraphs: [
          "En el detalle de revisión, esas fotos muestran «No verificada» y el motivo. Es información para que las mires con más cuidado: no impide aprobar ni rechazar.",
          "Si la persona hizo la prueba de vida, el detalle muestra las dos fotos de los giros (derecha e izquierda) junto a las demás. Si no se logró, ves el aviso «Prueba de vida no verificada» con el motivo: giro no detectado, o sin soporte cuando el celular no pudo hacerla. Tampoco impide aprobar ni rechazar.",
          "Una foto verificada tampoco es una aprobación. La revisión no comprueba si el rostro coincide con el del documento ni reemplaza tu criterio: las fotos de la prueba de vida te ayudan a ver que la persona estaba presente, pero esa decisión sigue siendo tuya.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Las capturas enviadas antes de esta revisión no muestran este aviso.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/11-carta-identidad-manual",
    title: "Carta de identidad de una validación manual",
    audience: "Todos",
    sectionId: "superadmin",
    keywords: [
      "carta de identidad",
      "carta selfie",
      "certificado de identidad",
      "certificado de validacion de identidad",
      "descargar certificado",
      "certificado en preparacion",
      "validacion manual aprobada",
      "codigo de integridad",
      "serie de la carta",
      "sello del fur",
      "consolidado",
      "expediente",
    ],
    summary:
      "Qué es la carta que FLIT emite al aprobar una identidad manual, dónde queda en el trámite y cómo descargarla.",
    blocks: [
      {
        id: "que-es",
        title: "Qué es",
        paragraphs: [
          "Cuando el Super Admin aprueba una validación de identidad manual, FLIT emite una carta con el resultado, los datos de la persona, sus fotos y su firma. Cumple el mismo papel que el certificado de una validación automática.",
          "La carta se genera una sola vez. Si esa identidad aprobada se reutiliza en otro trámite de la misma persona, ese trámite recibe la misma carta.",
        ],
      },
      {
        id: "tramite",
        title: "Dónde queda en el trámite",
        paragraphs: [
          "La carta entra al expediente y al consolidado, asociada a su actor. Si el trámite tiene varias personas en un mismo rol, cada una tiene su propia carta. En una persona jurídica, la carta es la de su representante legal.",
          "Un trámite puede combinar actores validados de forma automática y manual: cada uno conserva su propio documento.",
          "En el FUR, el sello de una identidad manual muestra la serie de la carta. El código de integridad completo se consulta en la carta.",
        ],
      },
      {
        id: "descargar",
        title: "Cómo descargarla",
        paragraphs: [
          "Paso 1. Abre el detalle de la validación aprobada, desde el trámite, la prevalidación o las validaciones manuales.",
          "Paso 2. Pulsa «Descargar certificado». El PDF se guarda en tu equipo.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si ves «Certificado en preparación», la carta aún no está lista. La aprobación sigue vigente: vuelve a intentarlo en unos minutos. Si al descargar aparece un mensaje de que aún no está disponible, también se resuelve intentando de nuevo.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/12-actualizar-documento",
    title: "Actualizar un documento de un trámite en cualquier estado",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "actualizar documento",
      "cargar documento",
      "reemplazar documento",
      "subir documento sin cambiar estado",
      "documento entregado",
      "documento aprobado",
      "version anterior",
      "historico",
      "observacion",
      "linea de tiempo",
      "trazabilidad",
      "consolidado",
      "documento final",
      "pestaña nueva",
    ],
    summary:
      "Cómo el equipo FLIT reemplaza un documento de un trámite sin pasarlo a Borrador: qué queda como versión anterior, cómo se ve en la línea de tiempo y qué pasa con el consolidado.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es y quién lo puede hacer",
        paragraphs: [
          "«Actualizar documento» permite cargar o reemplazar un documento de un trámite en cualquier estado: Borrador, Preparado, Asignado, Entregado, Aprobado, Anulado o Revocado. Ya no hace falta pasar el trámite a Borrador, subir el archivo y volver a moverlo.",
          "Solo lo tiene el Super Admin de FLIT. El gestor sigue subiendo documentos como siempre, solo en Borrador o en Subsanación.",
        ],
      },
      {
        id: "pasos",
        title: "2. Paso a paso",
        paragraphs: [
          "Paso 1. En Trámites, busca el trámite y abre «Acciones» en su fila.",
          "Paso 2. Elige «Actualizar documento». La ventana muestra el radicado y el estado actual del trámite.",
          "Paso 3. En «Tipo de documento» elige uno de los que pide ese tipo de trámite. Si ya hay un archivo de ese tipo, verás «El documento actual quedará como versión anterior».",
          "Paso 4. Elige el archivo (PDF, JPG, PNG o WEBP, hasta 20 MB).",
          "Paso 5. Escribe la observación: por qué actualizas el documento. Es obligatoria (hasta 1.000 caracteres) y el botón no se activa sin ella.",
          "Paso 6. Pulsa «Actualizar documento». Verás «Documento actualizado.» y el trámite sigue en el mismo estado.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si otro proceso ya cargó ese mismo documento al mismo tiempo, el sistema te lo avisa y no reemplaza nada: vuelve a abrir el trámite y revisa antes de intentarlo de nuevo.",
          },
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-actualizar-documento-admin",
            alt: "Flujo para actualizar un documento: desde Acciones se elige Actualizar documento, el tipo, el archivo y la observación obligatoria; el trámite no cambia de estado, el archivo anterior queda como versión anterior, la línea de tiempo registra la actualización y el consolidado se regenera al abrirlo",
            caption: "Actualizar un documento sin cambiar el estado del trámite.",
          },
        ],
      },
      {
        id: "anterior",
        title: "3. Qué pasa con el archivo anterior",
        paragraphs: [
          "El archivo anterior no se borra: queda como «Versión anterior» y se puede ver y descargar en «Ver documentos», en el detalle del trámite y en la vista del organismo de tránsito.",
          "El documento que cuenta para el trámite (el que va al consolidado y el que ve el organismo como vigente) es siempre el nuevo.",
        ],
      },
      {
        id: "trazabilidad",
        title: "4. Trazabilidad en la línea de tiempo",
        paragraphs: [
          "Cada actualización queda en «Línea de Tiempo del Trámite» como «Documento actualizado por el administrador», con fecha y hora, quién lo hizo, el estado en que estaba el trámite y la observación.",
          "La tarjeta dice qué documento se actualizó (por ejemplo, Improntas) y con qué archivo. El archivo anterior se consulta en «Ver documentos», marcado como «Versión anterior».",
          "La compañía ve la misma tarjeta en la línea de tiempo de su trámite.",
        ],
      },
      {
        id: "consolidado",
        title: "5. El consolidado",
        paragraphs: [
          "No tienes que hacer nada: al abrir «Ver consolidado» después de la actualización, el consolidado se vuelve a generar con el documento nuevo, también en Aprobado, Anulado o Revocado.",
          "En un trámite en estado final verás el aviso «Documento final»: es su expediente definitivo y solo se vuelve a generar si un administrador actualiza un documento.",
          "Los trámites migrados de FLIT 1 en estado final conservan su consolidado original.",
        ],
      },
      {
        id: "ver",
        title: "6. Cómo se ven los documentos",
        paragraphs: [
          "Al pulsar el ojo o «Ver», el documento se abre en una pestaña nueva del navegador, a pantalla completa. Mientras carga verás el carrito de FLIT.",
          "Si el documento trae un aviso (por ejemplo «Documento final»), aparece unos segundos en la pantalla donde estabas, abajo a la derecha.",
          "Si el archivo no se puede abrir o no se puede ver en el navegador, el aviso aparece en la pantalla actual con el botón «Descargar».",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Si el navegador bloquea las ventanas emergentes de FLIT, el documento se muestra en la misma pantalla, como antes. Para verlo en pestaña nueva, permite las ventanas emergentes de FLIT.",
          },
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/13-forzar-matricula",
    title: "Forzar la matrícula de un vehículo ya matriculado",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "forzar matricula",
      "matricula forzada",
      "vehiculo ya matriculado",
      "ir a traspaso",
      "numero de serie",
      "vin",
      "matricula inicial",
      "modificaciones del tramite",
    ],
    summary:
      "Qué ve cada perfil cuando el vehículo ya está matriculado y cómo el Admin FLIT puede forzar la matrícula.",
    blocks: [
      {
        id: "consulta",
        title: "1. Consulta por VIN o número de serie",
        paragraphs: [
          "En el paso 1 «Consulta del Vehículo» de Matrícula Inicial, el campo «Número VIN» acepta un VIN de 17 caracteres o un número de serie de 6 a 16 letras y números. Con una serie aparece debajo «Se consultará como número de serie.». Con menos de 6 caracteres verás «Ingresa un VIN de 17 caracteres o un número de serie de 6 a 16.».",
        ],
      },
      {
        id: "aviso",
        title: "2. El aviso «Vehículo ya matriculado»",
        paragraphs: [
          "Si el RUNT o FLIT reportan el vehículo como ya matriculado, sale el aviso con el Organismo de tránsito y la Fecha de registro (DD/MM/YYYY).",
          "Todos los perfiles ven «Cancelar» (queda el bloqueo de siempre) e «Ir a traspaso» (abre un traspaso nuevo desde cero): «Este vehículo ya cuenta con una matrícula registrada. Para continuar, inicia un traspaso.».",
          "Solo el Admin FLIT ve además «Forzar matrícula»: «Este vehículo ya cuenta con una matrícula registrada. Puedes iniciar un traspaso o, si corresponde, forzar la matrícula.».",
        ],
      },
      {
        id: "forzar",
        title: "3. Qué pasa al forzar",
        paragraphs: [
          "El semáforo muestra «Matrícula forzada» como advertencia, el trámite sigue y se puede radicar.",
          "Queda registrado en las Modificaciones del trámite: «Matrícula forzada: No → Sí», con quién lo hizo y cuándo.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "No se puede forzar si el RUNT no entrega el estado del vehículo.",
          },
        ],
      },
    ],
  },
];
