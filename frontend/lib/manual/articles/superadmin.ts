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
      "filtrar compañias",
      "filtros por columna",
      "buscar compania",
      "integraciones externas",
      "integracion persona natural",
      "rotar secreto",
      "bloquear integracion",
      "identificador y secreto",
      "comparendos de la compania",
      "nits monitoreados",
      "frecuencia de consulta",
      "consultas automaticas de comparendos",
    ],
    summary:
      "Alta y ciclo de vida de compañías y organismos, la ficha completa de cada compañía, entrada al hub OT y catálogo de causales de rechazo.",
    blocks: [
      {
        id: "companias",
        title: "1. Compañías",
        paragraphs: [
          "Administradores → Compañías. Catálogo de compañías B2B con el toggle «incluir OT» para ver también los organismos de tránsito en el mismo listado. Arriba de la tabla está el panel con NIT, Razón social, Estado y Fecha desde/hasta, con «Buscar» y «Limpiar». Además, cada columna con datos tiene un embudo en su encabezado para filtrarla (ver «Tablas: cómo leerlas y moverte entre páginas»); los filtros del panel y los de las columnas se combinan. La primera columna, «Código», muestra el consecutivo de cada compañía (COMP-0001, COMP-0002…); las compañías que ya existían recibieron el suyo según su antigüedad. «Crear compañía»: razón social, NIT, tipo de compañía (normal, Concesión o Marca Blanca) y, para Marca Blanca, dominio propio. El código no se escribe: el sistema asigna el siguiente consecutivo (COMP-0001, COMP-0002…) al guardar. «Activar / Desactivar» cambia el estado con confirmación; una compañía de tipo de sistema no se edita desde aquí.",
          "Abrir una fila lleva a la ficha completa de la compañía, con 8 pestañas, más «Comparendos» si el producto está encendido (y «Clientes hijos» y «Marca» si es cabeza de red):",
        ],
        bullets: [
          "Productos: enciende o apaga los productos de la suite para la compañía (Trámites, Comparendos, Diagnóstico). El cambio se aplica al instante, sin «Guardar todo», y queda en el historial. Cada producto muestra su estado escrito: Encendido, Apagado o Próximamente.",
          "Trámites: familias habilitadas (Matrículas, Traspaso, Otros), cada una en un acordeón con un resumen («Sin restricciones» o «N restricciones activas») y con el estado de cada opción escrito junto a su switch (por ejemplo Permitido o Bloqueado), más la lista blanca de trámites permitidos. Debajo, la sección «Improntas» tiene el interruptor «Generación de improntas» (visible solo para el Super Admin), con el estado escrito junto a él: Habilitada o Deshabilitada. Si lo desactivas, el asistente no genera la impronta automáticamente y el radicador la carga a mano; solo aplica a trámites nuevos. Se guarda con «Guardar todo».",
          "Configuración Empresa: cinco bloques con un índice de acceso rápido arriba. «Firma y documentos» (firma precargada desde el baúl y módulo de Resoluciones), «Notificaciones» (enrutamiento, avisos al aprobar o rechazar y sus destinatarios), «Cobro y recaudo» (métodos de recaudo), «Consultas y fuentes» (validar SOAT ante RUNT, fuente de comparendos, proveedores de consulta y de avalúo; el tiempo de espera de contingencia está en «Opciones avanzadas») y «Organismos de tránsito», con los bloqueos y restricciones que aplica cada uno. Las opciones elegidas se marcan en verde y la de Fasecolda aparece como obligatoria. Esa tabla y la de Bloqueos tienen un buscador arriba por nombre o código y, además, un embudo en el encabezado de cada columna (Organismo, Código, Estado; en Bloqueos, Estado en red); recorren todos los organismos, no solo la página que estás viendo.",
          "Representantes legales: un resumen de cuántos representantes no tienen firma ni identidad y paginación con «Filas por página». Encima hay un buscador por nombre o documento y, en el encabezado de cada columna (Representante, Documento, Trámites, Firma / Identidad), un embudo para filtrarla. La firma de cada representante se gestiona en su ficha.",
          "Mandatarios: el mismo formulario que ve el Administrador de la compañía, con modelo (Persona natural, Persona jurídica o Formato en blanco), forma de firma y vigencia. La lista muestra el modelo y la etiqueta de vigencia (Vigente, Por vencer, Vencido, Inactivo, Aún no vigente; guion en Persona jurídica y Formato en blanco). Tiene buscador por nombre o documento y un embudo en el encabezado de columnas como Mandatario, Documento, Modelo, Vigencia, Validación y Organismos; las acciones de cada fila son íconos (editar, dar de baja o reactivar, eliminar) con su nombre al pasar el mouse. Ver el artículo «Representantes legales y mandatarios» de Administrador de compañía.",
          "Usuarios: usuarios de la compañía con buscador y selectores de perfil, rol y estado arriba, un embudo en cada columna (Nombre, Correo, Perfil, Rol, Estado, Fecha) e «Invitar usuario».",
          "Integraciones externas: la conexión del portal de Persona Natural con la compañía (solo la ve el Super Admin). Se explica en el apartado «5. Integraciones externas de la compañía».",
          "Comparendos: los NITs que se monitorean y cada cuánto se consultan, para dejar listo el dashboard de la compañía (solo la ve el Super Admin y solo si el producto Comparendos está encendido en «Productos»). Se explica en el apartado «6. Comparendos de la compañía».",
          "Historial de Cambios: quién cambió qué y cuándo, con el campo en lenguaje claro y el valor anterior y el nuevo como etiquetas. «Ver detalle» abre los valores extensos. Arriba hay fechas, tipo de cambio y buscador, que actúan sobre la página cargada. Los embudos de las columnas (Fecha, Campo modificado, Valor anterior, Operador) filtran todo el historial de la compañía, no solo la página que ves; puedes buscar por lo que se ve, por ejemplo «Inicio de sesión» en Campo modificado o «Deshabilitada» en Valor anterior. Si en el rango propio la fecha inicial es posterior a la final, te avisa y no aplica.",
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
            alt: "Administración de compañías con el toggle de incluir organismos, la barra de filtros por columna y el listado con NIT, razón social, tipo y estado",
            caption: "Administración de compañías: el punto de entrada a la ficha de cada tenant.",
          },
        ],
      },
      {
        id: "companias-red",
        title: "2. Cabezas de red",
        paragraphs: [
          "Si la compañía es cabeza de red (Concesión o Marca Blanca), su ficha suma el panel de hijas: agregar un cliente a la red, activar o inactivar una hija e invitar usuarios para que la administren. La tabla de hijas y el Panel de red no tienen filtros arriba: se filtran con el embudo de cada columna (Razón social, NIT, Tipo, Estado y la fecha de vinculación).",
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
      {
        id: "integraciones-externas",
        title: "5. Integraciones externas de la compañía",
        paragraphs: [
          "En la ficha de la compañía, la pestaña «Integraciones externas» (solo Super Admin; los demás perfiles no la ven) administra la conexión que permite al portal público de Persona Natural hablar con FLIT 2 en nombre de esa compañía. La conexión solo puede consultar información, no modificarla. Cada compañía puede tener una sola conexión de Persona Natural activa a la vez.",
          "La tabla muestra, por cada conexión: el nombre y su identificador, el tipo (Persona Natural), la finalidad, el alcance (Solo lectura), el estado, el último acceso y la fecha en que se creó. Tiene filtros por Conexión y Estado, y paginación con «Filas por página». Los estados son: Activa; Bloqueada (indica hasta cuándo, o «Bloqueada hasta que se desbloquee» cuando la bloqueó una persona del equipo FLIT; también puede bloquearse sola por intentos fallidos) y Desactivada. Si una conexión activa aparece con la marca «Debe cambiar la clave», hay que generarle una clave nueva.",
        ],
        bullets: [
          "Crear: botón «Crear conexión». Escribe el nombre y, si quieres, la finalidad (los dos son opcionales: sin nombre se usa uno por defecto) y confirma con «Crear conexión». El botón aparece desactivado, con su explicación al lado, si la compañía ya tiene una conexión activa: primero hay que desactivarla.",
          "Ver la clave: al crear (y al generar una clave nueva) se abre una ventana con el identificador de la conexión y la clave secreta, y el botón «Copiar clave». La clave se muestra una sola vez: no se puede volver a ver ni recuperar. Cópiala, entrégala al servicio del portal por un canal seguro y cierra con «Ya la copié, cerrar». Si la pierdes, tendrás que generar una nueva.",
          "Generar una clave nueva: ícono de la llave en la fila → «Generar clave nueva». Se crea una clave nueva y se muestra una sola vez. Por defecto la clave anterior sigue sirviendo 24 horas para que el portal alcance a cambiarla; si sospechas que se filtró, marca «Dejar sin efecto la clave anterior ahora mismo». No se puede generar una clave nueva en una conexión bloqueada: primero desbloquéala.",
          "Bloquear y desbloquear: el candado de la fila. Bloquear impide que la conexión obtenga accesos nuevos hasta que alguien la desbloquee; los accesos que ya tenía siguen valiendo hasta que vencen (máximo 30 minutos). Desbloquear le permite volver a pedir accesos de inmediato con su clave vigente.",
          "Desactivar: ícono de apagar → «Desactivar». Es definitivo: la conexión no podrá obtener accesos ni volver a activarse; para reconectar el portal hay que crear una nueva. Una conexión desactivada ya no ofrece acciones.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Cada acción pide confirmación. Si el sistema no la puede aplicar (por ejemplo, otra persona ya la desactivó), el motivo se muestra en la misma ventana y no se cierra; recarga el listado para ver el estado actual.",
          },
          {
            variant: "info",
            text: "Si el listado no carga verás «No se pudieron cargar las conexiones» con la opción de reintentar; si la compañía aún no tiene conexiones, la pestaña te invita a crear la de Persona Natural con «Crear conexión».",
          },
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-rotar-secreto-integracion",
            alt: "Flujo para generar una clave nueva de una conexión externa: se confirma, se decide si la clave anterior queda sin efecto al instante o a las 24 horas, y se copia la clave nueva, que se muestra una sola vez, para entregarla al servicio del portal",
            caption: "Generar una clave nueva: la nueva se ve una sola vez.",
          },
        ],
      },
      {
        id: "comparendos-compania",
        title: "6. Comparendos de la compañía",
        paragraphs: [
          "En la ficha de la compañía aparece la pestaña «Comparendos» solo para el Super Admin y solo cuando el producto Comparendos está encendido en la pestaña «Productos»; si lo apagas, la pestaña desaparece. Desde ahí dejas listas las tarjetas del dashboard de Comparendos de la compañía sin salir de Trámites. Tiene dos secciones: «Documentos monitoreados» y «Frecuencia de consulta». Cada una carga por separado: si Comparendos no responde, verás el aviso con «Reintentar» en esa sección y el resto de la ficha sigue funcionando.",
        ],
        bullets: [
          "Documentos monitoreados: tabla con búsqueda (razón social o número), filtro de estado, nombre o razón social, tipo, número, estado (Activo o Inactivo), botón «Acciones» y «Filas por página». «Agregar documento» abre una ventana: elige el tipo de documento (NIT, cédula de ciudadanía, cédula de extranjería, tarjeta de identidad, pasaporte o carné diplomático). Con NIT escribes el número (el dígito de verificación es opcional, el sistema lo calcula) y, si quieres, la razón social; con los demás tipos escribes el número, sin dígito de verificación, y, si quieres, el nombre completo (si lo dejas vacío se toma el que traiga la consulta). Si el documento ya está monitoreado o el dígito de verificación no es válido, se explica en la misma ventana y no pierdes lo escrito.",
          "Editar un NIT: «Acciones» → «Editar». Puedes cambiar la razón social y el estado; el número no se edita (si está mal, elimínalo y créalo de nuevo). Un NIT inactivo deja de consultarse.",
          "Eliminar un NIT: «Acciones» → «Eliminar» y confirmar. Desaparece de la tabla y de las tarjetas del dashboard; su historial de comparendos se conserva.",
          "Frecuencia de consulta: arriba ves un estado general («Consultas activas», «Consultas pausadas» o «Sin configurar») con un resumen y los botones «Pausar» o «Reanudar». Debajo hay una tarjeta por canal con su horario, la última y la próxima consulta y el botón «Editar» (o «Configurar» si aún no tiene nada), que abre una ventana donde eliges proveedor, agenda («A horas fijas» con horas de Colombia en HH:mm, o «Cada cierto tiempo»), días hábiles y si el canal está encendido. Un proveedor no conectado aparece deshabilitado con su motivo.",
          "Activar y pausar: al guardar un canal encendido, las consultas se activan solas según su agenda. «Pausar» detiene todo hasta «Reanudar», sin tocar los datos. Sin configuración no se consulta nada: no hay una frecuencia por defecto.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si el listado de documentos está vacío verás «Esta compañía no tiene documentos monitoreados» con la invitación a agregar el primero. La consulta automática solo corre con el producto encendido, la configuración activa y el canal encendido con un proveedor conectado.",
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
      "carga masiva ocr",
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
          "La pantalla se organiza en cuatro pestañas: «Formatos de contrato», «Configuración por organismo», «Simulador» y «Mandatario de FLIT». En las tablas, cada fila agrupa sus opciones en un único botón «Acciones». Plantillas de Contrato Privado de Mandato por organismo. «Configurar mandato» fija la redacción que aplica el OT (plantilla, mandatario institucional / unión temporal, NIT, ciudad de cámara, sigla). «Configurar mandatario» define por compañía el tipo de mandato y el mandatario por defecto. El tipo dice quién ocupa el bloque del mandatario en el contrato: Mandatario de la compañía (firma el mandatario que la compañía registró, sea persona natural o jurídica; es el tipo por defecto), Institucional (organismo) (el organismo o su unión temporal actúa como mandatario) o Abierto (sin mandatario) (nombre, documento y firma quedan en blanco para llenarse a mano). La columna «Tipo de mandato» tiene una ayuda con esta explicación. En la tabla de organismos, la columna «Tipos por compañía» muestra Mandatario de la compañía (el tipo de un organismo nuevo y de toda compañía sin regla propia) y, si las hay, cuántas compañías están en Institucional o Abierto. En «Configurar mandatario», la tabla de compañías muestra la columna «Tipo de mandato» (Persona natural, Persona jurídica o Mandato abierto); una compañía sin regla propia aparece como Persona natural con la marca «Default». En Plataforma puedes cambiar el tipo de una compañía con el lápiz de su fila: Persona jurídica pide el nombre de la entidad (con NIT, ciudad de cámara y sigla opcionales), y Mandato abierto pide confirmación porque la compañía dejará de exigir firma de mandatario en ese organismo. En la sección «Formatos de contrato» una tabla lista cada formato con su nombre, tipo de mandato, versión vigente y fecha de la última edición (con paginación y «Filas por página»); no se pueden crear ni eliminar formatos. El lápiz de cada fila abre el editor: cambia el nombre y el tipo de mandato (el tipo es el valor por defecto del formato; la regla por compañía y organismo sigue mandando) y edita el texto de la plantilla con los botones de variables permitidas (por ejemplo {{placa}} o {{mandante_nombre}}). «Vista previa» abre un PDF de muestra del borrador sin publicarlo; si el texto usa una variable que no existe, se muestra la lista de variables inválidas y no se guarda. «Publicar» pide confirmación: el cambio aplica a los trámites nuevos, los contratos ya emitidos no cambian y requiere validación del PO y de jurídico. El historial muestra número, autor y fecha de cada versión y deja ver el texto de una anterior, sin restaurarla. Si un formato tiene la plantilla editada, su menú «Acciones» ofrece «Restablecer formato»: tras confirmar, el formato vuelve al texto original de FLIT para los mandatos que se generen desde ahora (la versión vigente pasa a «De fábrica»); el nombre, el tipo y el historial de versiones se conservan y los mandatos ya generados no cambian. La Automática no lo ofrece porque usa la plantilla de cada organismo. Si otra persona editó el mismo formato verás un aviso, la fila se recarga y tu texto se conserva. Esta sección solo la ve el Super Admin; el Admin OT y el Admin de Compañía no tienen la entrada de menú y la URL directa muestra acceso denegado. Si otra persona modificó la regla mientras editabas, verás un aviso, la fila se recarga con el tipo actual y no pierdes lo escrito. «Volver al default» quita la regla propia: la compañía vuelve al tipo de mandato del organismo, marcado como «Default», y el aviso de confirmación dice cuál es. La lista de redacciones del selector (y las tarjetas «Formatos de contrato») sale del catálogo del sistema y muestra el nombre vigente de cada formato; si la lista no carga verás un aviso con «Reintentar» y no se ofrecen opciones, y si un organismo guarda un formato que ya no existe se muestra su código sin romper la pantalla. Al cambiar la redacción en el selector, los campos de la entidad (nombre, NIT, ciudad de cámara y sigla) aparecen o se ocultan al instante, según la redacción elegida; el nombre es obligatorio cuando se muestran. El tipo por defecto de un organismo nuevo es Persona natural. En «Configuración por organismo», «Restablecer default» abre una confirmación que lista lo que se perderá (la redacción elegida, el mandatario general del OT y la plantilla propia, solo los que existan) y aclara que las reglas por compañía no se eliminan. Incluye simulador del contrato.",
          "Mandatario de FLIT: en la pestaña «Mandatario de FLIT» (solo Super Admin) registras a la persona de FLIT que acude como mandatario de las compañías. Es una persona natural que firma con validación de identidad; su ficha no tiene organismo. «Crear Mandatario de FLIT» pide nombre completo, tipo y número de documento, correo y vigencia (fija o por rango de fechas). No puede haber dos fichas con la misma identificación. Al guardar se abre la ficha y todavía no se envía el enlace. Cada fila tiene «Acciones»: «Ver ficha», «Editar» y «Desactivar» (con confirmación).",
          "Validación de identidad del Mandatario de FLIT: «Pendiente de validación» significa que no hay firma válida hasta que la persona valide su identidad; «En curso», que se envió el enlace y falta que lo complete; «Aprobada», que ya la validó y vale para las compañías asociadas. «Reenviar validación», dentro de la ficha, envía un único enlace al correo registrado; el aviso dice a qué correo se envió y para qué compañías vale. No hay reenvío por compañía y el botón desaparece cuando está Aprobada. Si el envío falla, el estado no cambia y se muestra el motivo.",
          "Compañías del Mandatario de FLIT: en la ficha, sección «Compañías asociadas», busca la compañía en «Asociar compañía». Antes de guardar se abre la tabla «Compañía y organismo | Firma hoy | Firmará»; los organismos con mandato institucional o abierto salen marcados «No se reemplaza». Nada cambia hasta pulsar «Confirmar». La asignación vale para todos los organismos de la compañía, incluidos los que se agreguen después, y no para sus compañías hijas.",
          "Reemplazo y retiro: si la compañía ya tiene otro Mandatario de FLIT, el mensaje nombra a quien sale y a quien queda. «Quitar» muestra la misma tabla y quién vuelve a firmar; la configuración anterior no se borra. Si la configuración cambió mientras revisabas, verás «La vista previa cambió», la tabla actualizada y no se guarda nada hasta que confirmes de nuevo.",
          "Activar, desactivar y contratos ya generados: en «Acciones» puedes «Desactivar» al Mandatario de FLIT y luego «Activar»lo de nuevo; conserva sus compañías y no repite la validación si sigue vigente. Al asociar o quitar una compañía, activar o desactivar, los contratos de mandato de los trámites sin entregar al organismo (borrador, preparado, preasignación y asignado) se vuelven a generar solos, en unos minutos, con quien corresponda. Los entregados, rechazados, aprobados, anulados y revocados no cambian. Tampoco se pueden actualizar los de un organismo que la compañía ya no tiene habilitado.",
          "Avisos de validación: con la identidad «Aprobada» no se envía otro enlace; con «En curso» la compañía queda asociada sin enviar otra validación. Mientras no esté aprobada sigue firmando el anterior.",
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
      {
        id: "carga-masiva-ocr",
        title: "6. Carga masiva de documentos (OCR)",
        paragraphs: [
          "Junto a Contingencia RUNT está «Carga masiva (OCR)»: el interruptor de la lectura OCR de la carga de documentos de varios trámites y el tamaño máximo del zip. Consulta el artículo «Configurar la carga masiva de documentos (OCR)» para el detalle.",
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
          "Gestiona módulos, permisos y roles del sistema, en 2 pestañas: Módulos y Permisos (las entradas navegables del sistema, con sus acciones) y Roles del sistema (que agrupan permisos y se separan en dos sub-pestañas: «Compañía» y «Organismo de Tránsito»). En cada fila, el botón «Acciones» reúne lo que puedes hacer: en un módulo, «Agregar permiso», desactivarlo o activarlo y eliminarlo; en un rol, «Editar permisos», desactivarlo o activarlo y eliminarlo (un rol de sistema no se puede eliminar, pero sí puedes corregir su nombre). El dock de cada usuario se filtra por los módulos accesibles de su rol; la API vuelve a validar cada permiso.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Quitar un permiso a un rol afecta de inmediato a todos sus usuarios. El Super Admin no pasa por RBAC: tiene bypass total.",
          },
          {
            variant: "info",
            text: "El editor de un rol es una sola lista, en este orden: «Datos del rol» (solo al crear: tipo de entidad, nombre y descripción), «Módulos» y «Tipos de servicio». No se escribe ningún código: la plataforma asigna uno interno a partir del nombre y ese código no cambia al renombrar. «Crear rol» y «Guardar permisos» guardan todo. Al editar cualquier rol ya creado, el cuadro «Editar rol» trae el campo «Nombre del rol»: corriges el nombre y los permisos y se guardan juntos (el nombre no puede quedar vacío); si falta el nombre, ves el aviso debajo del campo y el cursor queda allí. Sin tipos de servicio en el catálogo solo ves la lista de módulos.",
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
          "Cambio de documento: al filtrar el módulo «Trámites», cada documento que un Super Admin carga, reemplaza o retira aparece como «Cambio de documento», con la fecha y hora, su nombre marcado como Super Admin, el radicado y el documento afectados y el motivo. El retiro dice además «Documento retirado» y la carga de uno que faltaba, «Documento adjuntado». No se puede editar ni borrar.",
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
    slug: "4-superadmin/7-plataforma-persona-natural",
    title: "Plataforma: Persona Natural (trámites, organismos, tarifas, ajustes, contenido, reportes y diseño web)",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "persona natural",
      "portal persona natural",
      "portal del ciudadano",
      "estado de la configuracion",
      "que falta para ofrecer un tramite",
      "tarifas",
      "tarifa vigente",
      "nueva tarifa",
      "cambiar valores de una tarifa",
      "historial de tarifas",
      "derechos de transito",
      "servicio digital",
      "cotizaciones",
      "organismos habilitados",
      "ofrecer en el portal",
      "canal del punto",
      "enlace y qr",
      "codigo del organismo",
      "dejar de ofrecer",
      "tramites que ofrece el portal",
      "falta tarifa",
      "activo en flit",
      "ya no esta activo en flit",
      "tramite no disponible",
      "no aplican en este organismo",
      "cargo de transformacion sin valor",
      "tramites habilitados en flit 2",
      "ajustes del portal",
      "duracion de la sesion",
      "limite de consultas",
      "captcha",
      "soporte del portal",
      "preguntas frecuentes",
      "banners del portal",
      "enlaces legales",
      "politica de datos",
      "terminos y condiciones",
      "ver como quedaria",
      "publicar cambios",
      "cambios sin publicar",
      "publicaciones anteriores",
      "reportes del portal",
      "descargar excel portal",
      "medios de pago",
      "pasarela de pago",
      "valor de la gestion",
      "diseno web",
      "marca de la web",
      "logo de la web",
      "dominio principal",
    ],
    summary:
      "Cómo el Super Admin deja listo el portal de Persona Natural: qué trámites se ofrecen y en qué organismos, cuánto cuestan, los medios de pago, los ajustes, los textos que ve el ciudadano, los reportes y el diseño de la web.",
    blocks: [
      {
        id: "entrada",
        title: "1. Dónde está y qué falta configurar",
        paragraphs: [
          "Plataforma → «Persona Natural». Es la pantalla desde la que el equipo FLIT decide qué trámites puede hacer una persona natural desde el portal público, en qué organismos de tránsito y cuánto cuestan. Solo la ve el Super Admin con el permiso de administrar Persona Natural: los demás perfiles no tienen la entrada en el menú y, si abren la dirección directa, ven el mensaje «No tienes permiso para administrar el portal de Persona Natural.».",
          "Arriba está el «Estado de la configuración». Dice que para ofrecer un trámite al ciudadano necesitas tres cosas, y muestra cada una como «Hecho» o «Pendiente» con un botón que te lleva directo a donde se resuelve: 1. «Un tipo de trámite» (botón «Elegir trámites»), 2. «Un organismo de tránsito» (botón «Elegir organismos») y 3. «Una tarifa vigente» (botón «Configurar tarifas»). Debajo, una frase resume lo que el ciudadano ve hoy, por ejemplo «Hoy el ciudadano puede iniciar 2 tipos de trámite en 5 organismos de tránsito», o qué falta si todavía no puede iniciar ninguno. Si hay organismos habilitados sin tarifa, un aviso lo dice. Cuando los tres pasos están hechos, el panel se reduce a una sola línea («Configuración completa. Hoy el ciudadano puede iniciar…») con el botón «Ver pasos» para expandirlo; si falta algo, se muestra completo. El estado se actualiza solo cuando cambias algo.",
          "Debajo hay siete pestañas, en el orden de los pasos: «Trámites» (paso 1), «Organismos» (paso 2), «Tarifas» (paso 3), «Ajustes del portal», «Contenido», «Reportes» y «Diseño web». Un trámite que no está listo o un organismo que ya no está activo en FLIT no cuentan como «Hecho». Cada una carga cuando entras en ella y muestra los cuatro estados de siempre: cargando, vacío, error con «Reintentar» y con datos. Para conectar el portal con una compañía se usa, además, la pestaña «Integraciones externas» de la ficha de la compañía (ver «Compañías, organismos de tránsito y causales»).",
        ],
      },
      {
        id: "organismos-tramites",
        title: "2. Trámites y organismos",
        paragraphs: [
          "Aquí decides qué se ofrece en el portal, en dos pestañas separadas. Una regla manda sobre todo lo demás, y la pestaña «Trámites» la recuerda arriba: un trámite aparece cuando está activado, el organismo está habilitado y existe una tarifa vigente para esa combinación. Si falta algo, el ciudadano no lo ve.",
          "«Trámites» (paso 1, «Trámites que ofrece el portal») lista los trámites activos y publicados en FLIT 2. Solo aparecen los trámites que en FLIT 2 están activos, publicados y con el asistente encendido; si uno deja de cumplirlo, sale de la lista y el portal deja de ofrecerlo. Cada uno muestra su categoría, el interruptor «Ofrecer en el portal», si «Lo ve el ciudadano» (Sí, No o «Falta tarifa») y en cuántos organismos tiene tarifa. La tabla lista solo los trámites habilitados en FLIT 2, y todos se pueden ofrecer: ningún trámite de la lista tiene el interruptor bloqueado. En el portal web y en el punto, cada trámite pide los mismos datos propios que en FLIT 2 (por ejemplo, en un cambio de color se escoge el color nuevo y se adjunta el soporte), y el portal sigue siendo solo para personas naturales.",
          "«Organismos» (paso 2, «Organismos de tránsito») lista solo los organismos de tránsito activos en FLIT. Cada uno muestra su municipio y departamento, el interruptor «Ofrecer en el portal», el interruptor «Canal del punto» y cuántos trámites tiene con tarifa. Si un organismo habilitado deja de estar activo en FLIT, sigue en la lista marcado «Ya no está activo en FLIT» y solo puedes dejar de ofrecerlo. Tiene un buscador por nombre, municipio o departamento y filtros por Organismo, Departamento, «Ofrecer en el portal» y «Canal del punto». Ambas tablas tienen paginación con «Filas por página».",
          "«Canal del punto» es independiente de «Ofrecer en el portal». Encenderlo no publica el organismo en el portal, y apagar el portal no apaga el punto. Con el canal apagado la fila no muestra «Enlace y QR». Con el canal encendido, «Enlace y QR» abre un cuadro con la dirección de ese organismo, el botón «Copiar enlace» y el código QR de esa misma dirección. «Descargar QR» guarda la imagen para imprimirla. Si el organismo tiene dominios propios activos, la dirección y el QR usan su dominio principal y el cuadro lista los demás en «Otras direcciones activas del organismo». La placa y el documento no van en la dirección: quien atiende en el organismo entrega el enlace o el QR, y la persona los abre en el punto. Ahí ve «Iniciar» y «Consultar» (sin Cotizar), con los mismos trámites que el portal ofrece en ese organismo. Tras Iniciar con placa, documento y tipo, el punto muestra el Diagnóstico: si puede continuar o no, con los motivos, igual que en el portal web. Después de «Actores» sigue «Requisitos», con la misma pantalla del portal web: los documentos que pide FLIT 2.0 para ese tipo y organismo, que la persona carga o reemplaza ahí mismo, y en el traspaso el valor de venta, precargado con el avalúo de Fasecolda y editable. «Continuar» solo pasa a Pago cuando están todos los obligatorios; si falta alguno, la pantalla dice cuáles. Si el canal está apagado, el código no existe o el organismo no está activo en FLIT, la página explica el motivo y no deja entrar. Si el organismo ya no está activo en FLIT, el interruptor del canal queda bloqueado mientras esté apagado.",
        ],
        bullets: [
          "Ofrecer un trámite u organismo: usa el interruptor de la fila. Verás un aviso como «… ahora se ofrece en el portal.».",
          "Dejar de ofrecerlo: apaga el interruptor. Antes se abre una confirmación que explica que el ciudadano dejará de verlo hasta que lo vuelvas a activar (las tarifas ya configuradas se conservan); confirma con «Dejar de ofrecer» o cancela y no cambia nada.",
          "Encender el canal del punto: usa «Canal del punto» en la fila. El estado pasa a «Encendido» y aparece «Enlace y QR». Entrega esa dirección y el QR al organismo para que los publique en su sitio y en el punto.",
          "Apagar el canal: el interruptor vuelve a «Apagado» y «Enlace y QR» desaparece. Quien abra la dirección ve el motivo y no entra al trámite.",
          "Aviso «Falta tarifa»: el trámite o el organismo está activado pero no tiene tarifa vigente, así que el ciudadano no puede cotizar. El botón «Crear tarifa» de ese aviso te lleva a la pestaña «Tarifas».",
          "Si falta el sitio público del canal, el cuadro de «Enlace y QR» lo avisa y la dirección queda incompleta. Hay que configurarlo antes de entregar el enlace al organismo.",
        ],
        callouts: [
          {
            variant: "tip",
            text: "Habilitar un organismo no basta: también necesita una tarifa vigente. Si no ves un trámite en el portal, revisa primero las tres condiciones de la regla o mira el «Estado de la configuración».",
          },
        ],
      },
      {
        id: "tarifas",
        title: "3. Tarifas",
        paragraphs: [
          "Lista cuánto paga el ciudadano por cada trámite en el portal, agrupado por organismo y trámite. Cada fila muestra el organismo (o «Todos los organismos» si el valor aplica a todos), el trámite, los Derechos de tránsito, el Servicio digital FLIT, el Envío, otros cargos, desde cuándo rige y su estado: Vigente, Próxima (aún no rige) o Anterior (ya no rige). Los valores se ven en pesos, con puntos de miles. Tiene filtros por Organismo, Trámite, «Vigente desde» y Estado, y por defecto no muestra las anteriores: para verlas, filtra por Estado en el encabezado de esa columna.",
          "Una tarifa de un organismo tiene prioridad sobre el valor general del trámite. Los cargos que se pueden registrar son Derechos de tránsito, Servicio digital, Cambio de color, Conversión de combustible, Cambio de carrocería y Envío del documento. Si un trámite de transformación (color, combustible o carrocería) no tiene valor para ese cargo en la tarifa del organismo, el ciudadano ve «No aplican en este organismo» en lugar de un valor.",
        ],
        bullets: [
          "Crear una tarifa nueva: botón «Nueva tarifa». Elige el trámite y el organismo (o «Todos los organismos (valor general)»), indica desde qué fecha rige («Rige desde»; debajo ves «Desde el … el portal cotiza con estos valores») y escribe el valor en pesos de al menos un cargo; los puntos de miles se acomodan al escribir y también al borrar un dígito. Los Derechos de tránsito y el Servicio digital siempre se registran para un trámite concreto; «Todos los trámites (solo cargos adicionales)» sirve solo para los demás cargos.",
          "Cambiar los valores de una tarifa: en la fila, el lápiz «Cambiar valores de…». No se edita la tarifa anterior: se registra una nueva con otra fecha. Cada campo muestra el valor de hoy y solo viajan los que cambies. La tarifa anterior deja de regir el día antes del inicio de la nueva; si la nueva empieza la misma fecha, la reemplaza. Las tarifas anteriores ya no ofrecen cambiar valores.",
          "Fecha de inicio: puede ser hoy o una fecha futura; no se admite una fecha pasada.",
          "Ver el historial: ícono de historial en la fila («Ver historial de…»). Muestra, por cargo, los valores anteriores con su vigencia, estado y la fecha en que se registraron.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Las cotizaciones que ya se emitieron no cambian: una tarifa nueva solo aplica desde su fecha de inicio.",
          },
          {
            variant: "warning",
            title: "Mensajes frecuentes",
            text: "«La fecha de inicio no puede ser anterior a hoy.» Elige hoy o una fecha futura. «Ya hay una tarifa para este trámite y organismo que se cruza con esa fecha. Elige otra fecha de inicio.» Cambia la fecha de inicio. «Cambia al menos un valor para registrar el cambio.» No modificaste ningún valor. «Los derechos de tránsito y el servicio digital se registran siempre para un trámite concreto: elige el trámite.»",
          },
        ],
      },
      {
        id: "ajustes",
        title: "4. Ajustes del portal",
        paragraphs: [
          "Ajustes generales de cómo se comporta el portal para el ciudadano, ordenados en tarjetas. Si dejas un campo vacío, el portal usa su valor habitual, y ese valor se lee debajo del campo junto con el rango permitido. La unidad (minutos, días, consultas) se ve dentro del campo.",
          "Tres tarjetas: «Tiempos y límites» (Duración de la sesión, habitual 60 minutos; Días que se guarda un trámite sin enviar, habitual 30 días; Consultas por persona al día, habitual 10 consultas por hora; Consultas de todo el portal al día, habitual 2000 consultas), «Verificación anti-robots» (el captcha puede quedar en «Lo habitual del portal (activada)», «Activada» o «Desactivada») y «Contacto de soporte»: correo, teléfono y horario de atención (opcionales), pensados para que el ciudadano pida ayuda.",
          "Abajo hay una barra con el estado («Hay cambios sin guardar» o «No hay cambios por guardar») y la fecha de la última actualización. Para guardar usa «Guardar ajustes»; el botón queda inactivo mientras no haya cambios. Si hay cambios, «Descartar cambios» devuelve el formulario a lo guardado. Si un valor está fuera de rango o el correo no es válido, el mensaje aparece bajo el campo y no se guarda nada.",
        ],
        callouts: [
          {
            variant: "warning",
            title: "Si otra persona editó al mismo tiempo",
            text: "Verás el aviso «Alguien más cambió estos ajustes». Lo que escribiste se conserva en pantalla, pero para guardarlo debes pulsar «Cargar valores actuales» y volver a aplicar tus cambios.",
          },
        ],
      },
      {
        id: "contenido",
        title: "5. Contenido del portal",
        paragraphs: [
          "Administra lo que el ciudadano lee en el portal sin intervención técnica, en tres secciones: «Preguntas frecuentes», «Banners» y «Enlaces legales y de contacto». Lo que cambias aquí no lo ve el ciudadano hasta que lo publiques. El panel «Publicación del contenido» muestra «Lo que ve hoy el ciudadano» (el contenido por defecto del portal, o el que publicaste con su fecha y hora), dice «Hay cambios sin publicar» o «Todo está publicado» y trae «Ver cómo quedaría», «Publicaciones anteriores» y «Publicar cambios». Cada sección tiene su encabezado con un contador (por ejemplo «3 preguntas · 2 visibles») y su botón de agregar, y la tabla debajo.",
        ],
        bullets: [
          "Preguntas frecuentes: la lista abre con las preguntas que el portal ya muestra al ciudadano, para que puedas editarlas. «Nueva pregunta» pide la pregunta y la respuesta (texto simple, sin formato ni código) y si se muestra en el portal. En cada fila puedes editar, subir o bajar para cambiar el orden y usar el interruptor para mostrar u ocultar (ocultar pide confirmación). El formulario cuenta los caracteres (300 la pregunta, 2000 la respuesta) y muestra cómo se verá en el portal. Estado: Visible u Oculta. Filtra por Pregunta y Estado. El ciudadano sigue viendo el texto de siempre hasta que publiques.",
          "Banners: «Nuevo banner» pide el título, la imagen (JPG, PNG o WEBP de hasta 2 MB), una descripción de la imagen para quienes no pueden verla, un enlace opcional y, si quieres, «Mostrar desde» y «Mostrar hasta». Cada banner se puede editar, mover de orden y mostrar u ocultar con su interruptor (ocultar pide confirmación). Su estado es Vigente, Programado (aún no empieza), Vencido (ya terminó) u Oculto. La descripción de la imagen es para personas con discapacidad visual que usan lector de pantalla.",
          "Enlaces del portal: la Política de tratamiento de datos, los Términos y condiciones, el Contacto de ventas y el Video explicativo. Cada enlace dice «Configurado» o «Falta configurar»; son cuatro filas fijas, sin paginación. Edita cada uno con el lápiz (la dirección debe empezar por http:// o https://); en los dos enlaces legales, si no hay documento oficial déjalo vacío y el portal conserva su aviso actual. Los demás aceptan una página web, un correo o un teléfono según el caso.",
          "Ver cómo quedaría: muestra cómo lo vería el ciudadano con tus cambios, sin publicarlos todavía.",
          "Publicar cambios: pide confirmación y dice cuántas preguntas y banners visibles verá el ciudadano desde ahora. Avisa que lo que publicas reemplaza las preguntas y los banners que el portal muestra por defecto y que una publicación no se puede editar: para cambiar algo, haces el cambio y publicas otra vez. Confirma con «Sí, publicar». El botón está inactivo si no hay cambios por publicar.",
          "Publicaciones anteriores: lista cada publicación con su fecha y cuántas preguntas y banners tenía, de la más reciente a la más antigua.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Cada cambio de una pregunta, banner o enlace dice «… guardado. El ciudadano lo verá cuando publiques». Nada llega al ciudadano hasta que pulses «Publicar cambios».",
          },
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-publicar-contenido-persona-natural",
            alt: "Flujo de publicación del contenido del portal: se editan las preguntas, banners y enlaces, se revisa cómo quedaría, si está bien se publica y el ciudadano lo ve, y si no se vuelve a editar",
            caption: "De los cambios a lo publicado: el ciudadano solo ve lo que se publicó.",
          },
        ],
      },
      {
        id: "medios-de-pago",
        title: "6. Medios de pago de la web",
        paragraphs: [
          "La pestaña «Tarifas» tiene dos pasos, que ves como pestañas: «1 · Tarifas» (cuánto cuesta cada trámite) y «2 · Medios de pago» (en qué medio se cobra). En el paso 2, «Medios de pago» define qué se cobra en la web de persona. Si un valor no tiene monto, el botón «Definir precio» abre el formulario de la tarifa de ese trámite y, al cerrarlo, vuelves al paso 2 con el monto ya cargado. La tarjeta de «Pasarela de pago» enciende o apaga el medio y dice cuántos trámites se ofrecen. Debajo, cada trámite tiene una fila con su «Valor del trámite» y su «Valor de la gestión», y en la columna del medio eliges si cada uno se cobra, con el total y si «Se ofrece» en el portal. El total no incluye el envío ni las transformaciones, que se suman cuando aplican. La web no ofrece «PIN en caja»: ese medio solo existe en el punto de un organismo. El monto se define en las tarifas; aquí solo se ve.",
          "Si un trámite no tiene valor general, se muestra el mayor valor por organismo, porque a quien elija ese organismo sí se le cobrará. Cada organismo administra lo suyo desde su hub (ver «Portal Persona Natural del organismo: reportes, cobro, diseño y dominios»); el valor de la gestión solo lo mueve el Super Admin.",
        ],
      },
      {
        id: "reportes",
        title: "7. Reportes",
        paragraphs: [
          "La pestaña «Reportes» lista los trámites que llegaron por la web de persona y por los puntos de los organismos, con su canal, organismo, tipo de trámite, radicado, estado, fecha en que cayó, modalidad, valor del trámite y valor de la gestión. Filtra por los campos de la barra y descarga el resultado en Excel, con las mismas filas y columnas que ves en pantalla.",
        ],
      },
      {
        id: "diseno-web",
        title: "8. Diseño web",
        paragraphs: [
          "La pestaña «Diseño web» define el nombre, el logo y los colores de la web de persona. Lo que cambias se guarda como borrador y la vista previa muestra cómo quedará. Al publicar, la web muestra los colores y el logo desde la siguiente carga; los portales de los organismos no cambian.",
          "Sin diseño publicado, la web usa la marca FLIT. Al retirarlo, vuelve a la marca FLIT y tu borrador se conserva para publicarlo otra vez. Si los colores no se leerían bien, un mensaje lo dice y «Ajustar automáticamente» los corrige.",
        ],
      },
    ],
  },
  {
    slug: "4-superadmin/8-portal-persona-natural-recorrido",
    title: "Portal de Persona Natural y canal del punto: recorrido paso a paso",
    audience: "Todos",
    sectionId: "superadmin",
    keywords: [
      "portal persona natural",
      "canal del punto",
      "iniciar tramite persona natural",
      "esta placa esta registrada en",
      "placa de otro organismo",
      "placa ya tiene un tramite en proceso",
      "actores del tramite",
      "consulta automatica al runt",
      "volver a consultar",
      "no se encontro en runt",
      "validacion de identidad",
      "reenviar validacion de identidad",
      "identidad validada",
      "abrir validacion",
      "requisitos del tramite",
      "datos propios por tipo de tramite",
      "transformaciones",
      "cambio de color",
      "prenda",
      "que se hara con la prenda",
      "levantar prenda",
      "acreedor",
      "resumen del tramite",
      "editar resumen",
      "confirmacion del tramite",
      "tramite llega como borrador",
      "pago en caja",
      "generar pago en caja",
      "id del tramite",
      "vale hasta hoy",
      "esperando identidades",
      "tu tramite quedo",
      "recoge en este organismo",
      "en proceso de registro",
      "borrador en flit 2",
      "consolidado",
      "licencia de conduccion",
      "multas",
    ],
    summary:
      "Qué hace y qué ve la persona que inicia un trámite en el portal web o en el punto del organismo, desde Inicio hasta la confirmación, y cómo llega ese trámite a FLIT 2.",
    blocks: [
      {
        id: "inicio",
        title: "1. Inicio",
        paragraphs: [
          "La persona escribe la placa, su documento y elige el tipo de trámite. Antes de seguir, FLIT muestra el Diagnóstico: si puede continuar o no, con los motivos.",
          "En el portal web, si el organismo donde está registrada la placa no está habilitado, el portal no deja continuar y lo explica. En el punto, si la placa pertenece a otro organismo, el trámite no sigue y aparece el mensaje «Esta placa está registrada en X, no en Y. Este trámite debe hacerse en X.», donde X es el organismo de la placa y Y el del punto.",
          "Si el vehículo ya tiene un trámite abierto, aparece «Esta placa ya tiene un trámite en proceso…» y no se puede iniciar otro hasta que termine.",
        ],
      },
      {
        id: "actores-web",
        title: "2. Actores en el portal web",
        paragraphs: [
          "Al llegar a «Actores», FLIT consulta automáticamente al RUNT los datos del titular, de la licencia de conducción y de las multas, y los muestra con sus etiquetas. El documento del titular se ve pero no se puede editar.",
          "Si la consulta falla o la persona no aparece en el RUNT, se muestra el botón «Volver a consultar», que repite la consulta con el mismo documento. Si el sistema pide esperar, el botón se habilita cuando termina la cuenta regresiva. No aparece cuando ya se agotaron las consultas de la solicitud ni cuando las consultas están pausadas por el día.",
          "Al pulsar «Continuar», la validación de identidad se envía al correo de la persona. Si no llega, el botón de reenvío la manda otra vez. El estado se actualiza solo, en vivo, mientras la persona valida; cuando termina se ve «¡Identidad validada!».",
          "«Continuar» no espera a que la identidad esté aprobada, así la persona puede avanzar con los requisitos. El envío final del trámite sí la exige: sin identidad aprobada no se puede enviar.",
        ],
      },
      {
        id: "actores-punto",
        title: "3. Actores en el punto del organismo",
        paragraphs: [
          "En el punto la identidad se hace de forma automática en la misma estación: el botón «Abrir validación» lleva a la persona a validar ahí mismo.",
          "Aquí «Continuar» sí espera: solo avanza cuando el radicante aprobó la identidad.",
          "Si la consulta al RUNT falla o la persona no aparece, también está disponible el botón «Volver a consultar».",
        ],
      },
      {
        id: "requisitos",
        title: "4. Requisitos",
        paragraphs: [
          "Cada tipo de trámite pide sus propios datos, igual que en FLIT 2, además de los documentos del organismo. «Continuar» solo pasa a Pago cuando están todos los obligatorios; si falta alguno, la pantalla dice cuáles.",
          "Transformaciones (color, combustible, carrocería): cada una se muestra en su tarjeta, con la opción que se elige, el valor actual según el RUNT y el documento que se adjunta dentro de la misma tarjeta.",
          "Prenda: se muestra la información del RUNT, con el acreedor y su NIT ya cargados. Si el vehículo tiene prenda, aparece la pregunta «¿Qué se hará con ella?» con tres opciones, ninguna preseleccionada; responderla es obligatorio.",
          "Levantar la prenda dentro de un traspaso: el acreedor es opcional y se adjunta el documento del levantamiento. Levantar prenda como trámite propio: se muestra el acreedor que reporta el RUNT, se indica la entidad ante la que se levantó y se adjunta el documento.",
        ],
        callouts: [
          {
            variant: "info",
            text: "En el traspaso el valor de venta viene precargado con el avalúo de Fasecolda y se puede editar.",
          },
        ],
      },
      {
        id: "resumen",
        title: "5. Resumen y confirmación",
        paragraphs: [
          "El Resumen reúne, en este orden: Trámite, Vehículo, Titular y actores, Validación de identidad, Información del trámite, Documentos cargados y Valores. Cada sección trae el botón «Editar» para volver a corregirla.",
          "En el portal web, la pantalla de confirmación al enviar no muestra datos personales y sí el estado real de la identidad: aprobada o pendiente.",
          "En el punto del organismo no hay paso de Resumen: los pasos son Diagnóstico, Actores, Requisitos, Pago y Envío, y «Continuar» en Requisitos lleva directo a Pago. Allí no se envía el trámite desde el Resumen: el valor se ve en Pago.",
        ],
      },
      {
        id: "pago-punto",
        title: "6. Pago en el punto del organismo",
        paragraphs: [
          "En el punto, el trámite se paga en la caja del organismo. Antes de pagar, todas las personas del trámite deben haber validado su identidad: si falta alguna, la pantalla muestra quién falta y no deja pagar; cuando la última valida, el pago se habilita solo.",
          "La pantalla abre con la tarjeta «Resumen del cobro»: placa, tipo de trámite, la tarifa del organismo, el valor de FLIT y el total a pagar. Debajo está la tarjeta «Pago en caja». No hay envío a domicilio: el documento se recoge en el organismo. El botón «Atrás» regresa a Requisitos.",
        ],
        bullets: [
          "Al llegar a Pago, el pago en caja se genera solo: no hay que pulsar nada. Aparece el ID del trámite (por ejemplo PN-2026-000123), con un botón para copiarlo, el total y «Vale hasta hoy a las 11:59 p. m.».",
          "La persona va a la caja con ese ID. Cuando la caja confirma el cobro, la pantalla del punto pasa sola al cierre.",
          "Si el día terminó sin pagar, el ID vence: pulsa «Generar pago en caja de nuevo» y el total se calcula de nuevo con los precios vigentes.",
          "Si recargaste la página o la caja anuló el cobro, entra a «Consultar mi trámite» con la placa y el código, pulsa «Retomar el pago» y escribe la cédula de quien radicó. Si la caja anula el cobro mientras ves el cierre, la pantalla vuelve sola a Pago con el aviso «La caja anuló el cobro. Genera el pago de nuevo.».",
          "Si no se alcanza a generar el pago, la pantalla dice el motivo y ofrece «Reintentar».",
          "Si el total es $0, la pantalla muestra «Confirmar» y sigue al cierre sin ir a la caja.",
          "Si el trámite no tiene precio en el organismo, o el organismo no tiene habilitado el pago en caja, la pantalla lo dice y no deja continuar.",
        ],
      },
      {
        id: "cierre-punto",
        title: "7. Envío (cierre) en el punto",
        paragraphs: [
          "Con el pago confirmado, la persona ve un círculo verde con el mensaje «¡Tu trámite quedó! Recoge en este organismo.» y una tabla con el ID del trámite, el tipo, el número de radicado (o «En registro» si aún no llega) y el organismo, con el botón «Copiar ID». Más abajo están las tarjetas «Valor pagado» (con el medio) y «Vehículo». Si ya llegó a FLIT 2, la tabla muestra su radicado de FLIT 2.",
          "Durante los primeros 15 minutos después del cobro en caja, el organismo todavía puede anular un cobro hecho por error; en ese tiempo el cierre dice «Tu trámite está en proceso de registro» (con un reloj en vez del visto bueno) y se consulta después con el ID del trámite. Luego el trámite pasa a FLIT 2.",
          "Si la persona dio un correo propio, le llega un aviso con su ID y el lugar donde recoge. «Consultar trámite» abre la consulta con el ID ya escrito.",
        ],
      },
      {
        id: "flit2",
        title: "8. Qué pasa en FLIT 2",
        paragraphs: [
          "Los trámites que llegan del portal quedan en FLIT 2 como borrador, con todos sus documentos cargados, incluido el consolidado. El equipo del organismo los revisa y los radica como cualquier otro trámite.",
          "Los del punto del organismo llegan solo después de pagar, y su detalle muestra «Pagado en caja» (o «Sin cobro») con el valor, el medio y la fecha. No se vuelve a cobrar en FLIT 2.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Capturas pendientes: este artículo aún no tiene imágenes del portal ni del punto; se agregarán cuando el pipeline de capturas cubra esos portales.",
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
          "Se activa sobre cualquier validación que no esté aprobada y vigente. Al activarla, la persona recibe un enlace nuevo por correo, vigente 30 días. FLIT guarda el ID de la validación que estaba en curso con el proveedor por si la persona la termina igual (ver «Aprobación del proveedor después de activar el manual»).",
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
          "Queda registrado quién decidió y cuándo: el detalle del caso muestra, por ejemplo, «Aprobada por Ana Pérez el 18/11/2026 10:30» o «Rechazada por …».",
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
      "motivo",
      "observacion",
      "reemplazar archivo",
      "borrar documento",
      "asistente",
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
          "Solo la ve el rol Super Admin de FLIT: ningún permiso suelto la habilita para otro rol. El gestor sigue subiendo documentos como siempre, solo en Borrador o en Subsanación.",
        ],
      },
      {
        id: "pasos",
        title: "2. Paso a paso",
        paragraphs: [
          "Paso 1. En Trámites, busca el trámite y abre «Acciones» en su fila.",
          "Paso 2. Elige «Actualizar documento». La ventana muestra el radicado y el estado actual del trámite.",
          "Paso 3. En «Tipo de documento» elige uno de los que pide ese tipo de trámite. Si ya hay un archivo de ese tipo, verás el aviso de que el documento actual quedará como versión anterior.",
          "Paso 4. Elige el archivo (PDF, JPG, PNG o WEBP, hasta 20 MB).",
          "Paso 5. Escribe el motivo: por qué cambias el documento. Es obligatorio (hasta 1.000 caracteres) y el botón no se activa sin él.",
          "Paso 6. Pulsa «Reemplazar archivo» (si ese documento ya estaba cargado) o «Adjuntar archivo» (si faltaba). Mientras sube dice «Subiendo…». Al terminar verás «Documento actualizado.» y el trámite sigue en el mismo estado. Con «Cancelar» no se guarda nada.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "En FLIT el organismo de tránsito ve el archivo nuevo; lo que ya haya recibido por fuera o haya descargado no se actualiza ni se le reenvía. En Rechazado la ventana avisa que el organismo ya recibió el documento anterior: al volver a radicar, verifica que vaya el nuevo.",
          },
          {
            variant: "info",
            text: "Si otro proceso ya cargó ese mismo documento al mismo tiempo, el sistema te lo avisa y no reemplaza nada: vuelve a abrir el trámite y revisa antes de intentarlo de nuevo.",
          },
        ],
        media: [
          {
            kind: "diagram",
            id: "flujo-actualizar-documento-admin",
            alt: "Flujo para actualizar un documento: desde Acciones se elige Actualizar documento, el tipo, el archivo y el motivo obligatorio; el trámite no cambia de estado, el archivo anterior queda como versión anterior, el historial y la línea de tiempo registran «Cambio de documento» y el consolidado anterior se retira hasta que se arme de nuevo",
            caption: "Actualizar un documento sin cambiar el estado del trámite.",
          },
        ],
      },
      {
        id: "asistente",
        title: "Desde el asistente del trámite",
        paragraphs: [
          "En Borrador o Subsanación no necesitas salir del asistente. Al reemplazar un documento ya cargado, o al pulsar «Borrar» (o «Eliminar» en las casillas que admiten varios archivos), se abre una ventana que pide el «Motivo» (obligatorio, hasta 1.000 caracteres). Confirma con «Reemplazar archivo» o «Borrar documento».",
          "Aplica a los documentos del asistente, incluidos el certificado de blindaje, el de Cámara de Comercio, el soporte de prenda, la escritura del representante legal y los soportes de cambio de color, combustible o carrocería. En la «Carga Masiva» se pide un solo motivo para todos los documentos que se van a reemplazar.",
          "En los dos casos la versión anterior se conserva y solo la ve el Super Admin. Con el motivo vacío no se puede confirmar, y con «Cancelar» no se sube ni se borra nada. Cargar un documento que faltaba no pide motivo.",
          "Si una parte deja de ser persona jurídica, la ventana también aparece para retirar su certificado de Cámara de Comercio; si cancelas, el certificado se conserva en el trámite.",
          "Los demás roles reemplazan y borran como siempre, sin esta ventana.",
        ],
      },
      {
        id: "anterior",
        title: "3. Qué pasa con el archivo anterior",
        paragraphs: [
          "El archivo anterior no se borra: queda guardado como documento anterior y solo lo ve el rol Super Admin. La compañía y el organismo de tránsito ven únicamente el vigente.",
          "Para compararlo, abre «Ver documentos», los documentos del detalle del trámite o la vista del organismo de tránsito. Dentro de la fila del documento pulsa «Documentos anteriores»: salen del más reciente al más antiguo, cada uno con la fecha y hora (DD/MM/YYYY HH:mm), quién lo reemplazó, el motivo, «Ver» y «Descargar».",
          "Si un documento se retiró sin reemplazo dice «Retirado» y, cuando no queda una fila de ese tipo, aparece aparte con su nombre. Si no hay ninguno verás «Este trámite no tiene documentos anteriores.»; si la consulta falla, pulsa «Reintentar».",
          "El documento que cuenta para el trámite (el que va al consolidado y el que ve el organismo como vigente) es siempre el nuevo.",
        ],
      },
      {
        id: "trazabilidad",
        title: "4. Trazabilidad en la línea de tiempo",
        paragraphs: [
          "Cada cambio queda como «Cambio de documento · nombre del documento» en «Estado del trámite» (el panel que se abre desde el estado, en el listado) y en «Línea de Tiempo del Trámite», con «Ejecutado por», el motivo y la fecha y hora. En la línea de tiempo, además, «Rol» dice «Super Admin». También queda en Auditoría, módulo «Trámites».",
          "La tarjeta incluye el bloque «Documento» (por ejemplo, Improntas), «Archivo nuevo» y «Archivo anterior», cada uno con «Ver» para abrirlo. Si era la primera vez que se cargaba ese tipo, dice «No había un archivo anterior».",
          "La compañía y el organismo de tránsito ven la línea con el motivo, sin acceso al archivo anterior.",
        ],
      },
      {
        id: "consolidado",
        title: "5. El consolidado",
        paragraphs: [
          "Después de cambiar un documento, el consolidado y el consolidado maestro que contenían el anterior se retiran del trámite, incluido el cargado a mano. Quedan en «Documentos anteriores» con su nombre («Consolidado» o «Consolidado maestro»), visibles solo para el Super Admin. Al abrir «Ver consolidado» se arma de nuevo con el documento nuevo, también en Aprobado, Anulado o Revocado.",
          "El consolidado maestro de un trámite ya radicado no se vuelve a armar: verás «El trámite aún no tiene consolidado generado. Si se cambió un documento, el anterior se retiró del trámite.»",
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
  {
    slug: "4-superadmin/14-configurar-carga-documentos-ocr",
    title: "Configurar la carga masiva de documentos (OCR)",
    audience: "Super Admin",
    sectionId: "superadmin",
    keywords: [
      "carga masiva ocr",
      "carga de documentos con ocr",
      "lectura ocr",
      "interruptor ocr",
      "apagar ocr",
      "tamano maximo del zip",
      "zip",
      "ocr no disponible",
      "ocr apagado",
      "plataforma",
      "carga masiva de documentos",
    ],
    summary:
      "Cómo encender o apagar la lectura OCR de la carga masiva de documentos entre trámites y cambiar el tamaño máximo del zip, con motivo obligatorio.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué controla esta pantalla",
        paragraphs: [
          "En Plataforma, junto a Contingencia RUNT, está «Carga masiva (OCR)». Controla cómo funciona «Cargar documentos» (la carga de documentos de varios trámites a la vez) para todas las compañías. No cambia la lectura OCR que se hace dentro de un trámite.",
          "Solo la ven los usuarios con el permiso correspondiente (el Super Admin FLIT). Si no lo tienes, la dirección responde como página no encontrada.",
        ],
        bullets: [
          "«Lectura OCR en la carga masiva»: encendida, cada archivo se valida y se extraen sus datos; apagada, los archivos se cargan sin OCR y el tipo sale del nombre del archivo o del selector.",
          "«Tamaño máximo del zip»: se aplica a los lotes nuevos. Va entre 20 MB y 1 GB (1024 MB); por defecto 200 MB.",
          "Debajo ves el último cambio: quién, cuándo y el motivo. Si nunca se ha cambiado, dice «Sin cambios registrados: se usan los valores por defecto.».",
        ],
        media: [
          {
            kind: "image",
            src: "/manual/screenshots/admin-carga-ocr.png",
            alt: "Pantalla Carga masiva (OCR) con el interruptor de lectura OCR, el tamaño máximo del zip y el último cambio registrado",
            caption: "Plataforma → Carga masiva (OCR).",
          },
        ],
      },
      {
        id: "cambiar",
        title: "2. Cómo cambiar un valor",
        paragraphs: [],
        bullets: [
          "Paso 1. Entra a Plataforma → «Carga masiva (OCR)».",
          "Paso 2. Para el OCR, mueve el interruptor. Para el zip, pulsa «Cambiar» y escribe el nuevo tamaño en MB (número entero entre 20 y 1024).",
          "Paso 3. Escribe el «Motivo (obligatorio)». No incluyas datos personales.",
          "Paso 4. Confirma. El interruptor solo cambia cuando el sistema confirma el guardado; si falla, queda como estaba y se avisa «No se pudo guardar».",
        ],
        callouts: [
          {
            variant: "info",
            text: "Si la pantalla no carga, aparece «No se pudo cargar la configuración» con el botón «Reintentar».",
          },
        ],
      },
      {
        id: "efectos",
        title: "3. Qué ven los usuarios",
        paragraphs: [],
        bullets: [
          "Con el OCR apagado, la ventana «Revisa antes de cargar» avisa que la lectura está apagada y los archivos llevan la marca «OCR apagado»: el tipo sale del nombre del archivo o del selector.",
          "Si el OCR está encendido pero falla en un archivo, el archivo muestra «OCR no disponible»: se carga sin validar y el usuario lo revisa.",
          "Un zip que supere el tamaño máximo se rechaza con un mensaje que pide dividirlo en dos cargas.",
          "Los lotes que ya estaban en curso no cambian: el nuevo tamaño aplica a los lotes nuevos.",
        ],
      },
    ],
  },
];

