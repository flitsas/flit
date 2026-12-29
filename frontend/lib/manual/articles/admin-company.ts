import type { ManualArticle } from "../types";

/**
 * HU-H (Fase 3) — sección «Administración de compañía»: lo que ve y decide el rol AdminCompany.
 * Fuentes: `components/admin/companies/*` (pestañas y copy real), `components/admin/branding/*`,
 * `components/admin/domain/*`, `components/admin/generacion-documental/*`,
 * `docs/guia-mandatarios-contrato-mandato.md`, épicas #12235 (red) y #12237 (marca blanca).
 */
export const ADMIN_COMPANY_ARTICLES: ManualArticle[] = [
  {
    slug: "3-admin-company/1-consola",
    title: "Consola de administración de la compañía",
    audience: "Admin de Compañía",
    sectionId: "admin-company",
    keywords: [
      "administracion",
      "mi empresa",
      "configuracion empresa",
      "politicas",
      "proveedores de consulta",
      "avaluo",
      "lista blanca",
      "organismos habilitados",
      "placas preasignadas",
      "documentos personalizados",
      "historial de cambios",
      "guardar todo",
      "vista restringida",
      "representantes legales",
      "mandatarios",
      "equipo flit",
      "soporte",
      "usuarios de la hija",
      "que ves en administracion",
    ],
    summary:
      "Qué ves hoy en «Administración», qué gestiona directamente el equipo FLIT y cómo pedirle un cambio.",
    blocks: [
      {
        id: "entrar",
        title: "1. Qué ves al entrar",
        paragraphs: [
          "Píldora «Administración» del dock (solo Administrador de compañía). Hoy se abre directo en dos pestañas: Representantes legales y Mandatarios. Es un cambio a propósito: antes veías la ficha completa de tu compañía (Trámites, Configuración Empresa, Usuarios, Historial de Cambios); esas secciones ahora las gestiona el equipo FLIT para proteger cambios sensibles.",
          "Si administras una compañía hija desde el panel «Red de clientes» (solo cabezas de Concesión o Marca Blanca) y abres su ficha, ves una tercera pestaña, Usuarios, propia de esa hija: ahí resetas contraseñas y suspendes o desactivas sus usuarios. La tabla tiene buscador, selectores de perfil, rol y estado, y un embudo en cada columna (Nombre, Correo, Perfil, Rol, Estado, Fecha).",
        ],
        callouts: [
          {
            variant: "info",
            text: "No es un permiso que te falte ni un error de la plataforma: la ficha completa quedó reservada al equipo FLIT. Sigue leyendo para saber qué puedes hacer tú y a quién pedirle el resto.",
          },
        ],
      },
      {
        id: "tus-pestanas",
        title: "2. Lo que gestionas tú mismo",
        paragraphs: [],
        bullets: [
          "Representantes legales: registra a quienes representan a tu compañía, sus escrituras y su firma del baúl. Ver «Representantes legales y mandatarios».",
          "Mandatarios: registra quién firma el contrato de mandato ante cada organismo por cuenta de tu compañía. Ver «Representantes legales y mandatarios».",
          "Usuarios de una hija de tu red (solo si la administras desde el panel de red): resetear contraseñas y suspender o desactivar sus usuarios.",
          "Usuarios de tu propia compañía: no vive en esta ficha, es el módulo «Usuarios» del dock, con el mismo alcance de siempre (resetear contraseñas, suspender o desactivar; eliminar sigue siendo del equipo FLIT). Desde allí también ajustas los «Permisos por módulo» de cada persona, dentro de tu tope, y consultas la pestaña «Auditoría de permisos» con los cambios de tu compañía.",
        ],
      },
      {
        id: "pide-a-flit",
        title: "3. Qué gestiona el equipo FLIT (y cómo pedir un cambio)",
        paragraphs: [
          "Estas áreas ya no las editas desde tu consola. Para cualquier ajuste, escribe al equipo FLIT desde Ayuda → Soporte indicando el NIT de tu compañía y el cambio puntual que necesitas:",
        ],
        bullets: [
          "Trámites: qué familias puede radicar tu compañía (matrículas, traspasos, otros) y sus restricciones («Solo vehículos propios», validar SOAT ante el RUNT, etc.).",
          "Configuración Empresa: proveedores de consulta y de avalúo, a quién avisar al aprobar o rechazar un trámite, la lista blanca de correos para invitaciones, y los organismos de tránsito habilitados para tu compañía.",
          "Plantillas y documentos personalizados: los que se generan dentro de los trámites.",
          "Placas preasignadas: consulta de las placas que los organismos te han asignado.",
          "Historial de Cambios: quién cambió qué configuración de tu compañía y cuándo.",
        ],
      },
      {
        id: "otras-piezas",
        title: "4. Otras piezas de tu administración",
        paragraphs: [
          "Estas no viven dentro de esta ficha, pero también son parte de tu administración:",
        ],
        bullets: [
          "Red de clientes: píldora aparte del dock, solo si tu compañía es cabeza de Concesión o Marca Blanca. Ver «Red de clientes».",
          "Marca y dominio de la red: pestaña «Identidad de marca» del panel de Red de clientes, solo si tu compañía es cabeza Marca Blanca. Ver «Marca y dominio de la red».",
          "Generación documental: píldora aparte del dock, solo si tu rol tiene habilitado ese módulo. Ver «Generación documental sin trámite».",
        ],
      },
    ],
  },
  {
    slug: "3-admin-company/2-representantes-mandatarios",
    title: "Representantes legales y mandatarios",
    audience: "Admin de Compañía",
    sectionId: "admin-company",
    keywords: [
      "representante legal",
      "representantes legales",
      "mandatario",
      "mandatarios",
      "firma del baul",
      "baul de firmas",
      "escritura",
      "empresas representadas",
      "vigencia del mandatario",
      "por vencer",
      "validacion de identidad del mandatario",
      "identidad vencida",
      "valida hasta",
      "aviso de vencimiento",
      "ampliar rango",
      "acordeon por compania",
      "nit",
      "bloque de identidad",
      "filtrar mandatarios",
      "filtros por columna",
      "modulo identidad",
      "estado de identidad",
    ],
    summary:
      "Cómo registrar representantes legales (con escrituras y firma) y mandatarios que firman el contrato de mandato ante cada organismo.",
    blocks: [
      {
        id: "representantes",
        title: "1. Representantes legales",
        paragraphs: [
          "Pestaña «Representantes legales»: un directorio en acordeón, una fila por representante que despliega sus datos, las compañías que representa agrupadas por NIT (con la escritura asociada a cada una) y su firma del baúl. La firma se asocia desde la propia ficha del representante; ya no hay un baúl suelto por separado.",
          "Cada ficha muestra siempre un bloque de «Validación de identidad» con dos etiquetas fijas —el estado de su Identidad y el de su Firma del baúl— solo para consultar. Ya no hay botones de enviar o reenviar validación desde aquí: si el representante necesita una identidad vigente, el bloque te lleva al módulo Identidad. Si la persona ya tiene una validación aprobada y vigente allí, se asocia sola al guardar.",
        ],
        bullets: [
          "Registra la persona (tipo y número de documento, nombre; correo, dirección y ciudad opcionales).",
          "Dentro de su ficha, asocia las empresas que representa: por cada NIT, adjunta la escritura de constitución o poder (PDF) que respalda esa representación en los documentos del trámite.",
          "Asocia la firma del baúl para que los documentos la estampen automáticamente.",
          "Encontrar a alguien: encima del directorio hay un buscador por nombre o documento y, en el encabezado de cada columna (Representante, Documento, Trámites, Firma / Identidad), un embudo para filtrarla; los dos se combinan. La firma de cada representante se gestiona en su ficha. Cómo funcionan los embudos: ver «Tablas: cómo leerlas y moverte entre páginas».",
        ],
      },
      {
        id: "mandatarios",
        title: "2. Mandatarios",
        paragraphs: [
          "El mandatario recibe el poder del mandante (vendedor o radicador) y gestiona ante el organismo por cuenta de tu compañía. Para aparecer como opción en un trámite debe estar activo, habilitado en el organismo del trámite y aplicar a la empresa que otorga el mandato.",
        ],
        bullets: [
          "Registrar / Editar mandatario: primero eliges el modelo. Persona natural: nombre, documento, correo (obligatorio, porque ahí enviamos el enlace de validación de identidad), forma de firma (Baúl de firmas o Validación de identidad) y vigencia (Fija o Rango de fechas con inicio y fin). Con Baúl de firmas aparece el selector de la firma del baúl. Persona jurídica: nombre y NIT de la entidad, sin firma personal. Formato en blanco: no se piden datos; el sistema solo entrega el PDF sin firma.",
          "Validación de identidad del mandatario: al guardar un mandatario nuevo con Validación de identidad, le enviamos un enlace al correo para que valide su identidad; antes de guardar el formulario te lo avisa. Solo cuenta la validación hecha para ese mandatario (no la que la misma persona haya hecho como comprador o vendedor). Al editar, la ficha muestra el estado: «Pendiente de validación» (aún sin firma válida), «En curso», «Aprobada», «Identidad vencida» o «Enlace vencido», y el botón «Reenviar validación» para volver a enviar el enlace (te confirma el correo de destino y se deshabilita mientras envía). «Reenviar validación» solo aparece mientras la identidad no esté aprobada. Si cambias el tipo o el número de documento, o pasas de Baúl de firmas a Validación de identidad, el formulario te avisa antes de guardar que se enviará una nueva validación y que la anterior deja de contar. Con Baúl de firmas, Persona jurídica o Formato en blanco no aparece este bloque. Reactivar un mandatario no envía ninguna validación. Los mandatarios anteriores con Validación de identidad aparecen como «Pendiente de validación» hasta que completen el nuevo flujo; los de Baúl de firmas siguen igual.",
          "Vencimiento de la identidad del mandatario: si el mandatario firma con Validación de identidad y su vigencia es un Rango de fechas, su identidad aprobada vale hasta el último día del rango. En la columna «Validación» verás «Aprobada» y debajo «Válida hasta DD/MM/AAAA». Al día siguiente del fin del rango pasa a «Identidad vencida» (amarillo) con «Venció el DD/MM/AAAA. Amplía el rango de vigencia para que vuelva a contar.». No hace falta otra validación: edita el mandatario, amplía la fecha fin y guarda; la etiqueta vuelve a «Aprobada». Si pasas el rango a vigencia Fija, la identidad deja de vencer. «Identidad vencida» no es lo mismo que «Enlace vencido», que indica un enlace que la persona no completó. Con la identidad aprobada (vigente o vencida) no se ofrece «Reenviar validación»; si lo intentan, el sistema responde «La identidad ya está aprobada. Para que vuelva a contar, amplía el rango de vigencia del mandatario.».",
          "Aviso por correo al mandatario: desde 5 días antes del fin del rango, el mandatario recibe un correo diario (al mismo correo al que le llegó el enlace de validación) con la fecha de vencimiento y los días que faltan; el último día, el correo dice que vence hoy. El correo no trae un enlace nuevo: solo le recuerda pedir que le amplíen el rango. Los avisos se detienen si amplías el rango, lo pasas a vigencia Fija o desactivas al mandatario. Persona jurídica, Formato en blanco y Baúl de firmas no reciben este aviso.",
          "Organismos donde aplica: solo se ofrecen los habilitados para tu compañía. La firma de forma física ya no se ofrece.",
          "Sobre la lista se indica el formato de contrato de cada organismo habilitado, con el nombre vigente del catálogo. Lista de mandatarios: cada fila muestra el modelo, una columna «Validación» (solo con Validación de identidad) y una etiqueta de vigencia con texto e ícono: verde «Vigente», naranja «Por vencer» (faltan 7 días o menos para el fin), rojo «Vencido», rojo «Inactivo» y azul «Aún no vigente» si el rango todavía no empieza. En rango de fechas se indica hasta cuándo. Si el organismo de tránsito configuró un mandatario para tu compañía, su fila se ve en gris con un candado y la leyenda «Configurado por el organismo de tránsito»: puedes consultarlo, pero no editarlo ni eliminarlo (solo el organismo). Los mandatarios que registraste tú conservan sus acciones.",
          "Mandatario creado por el organismo: si un organismo de tránsito creó el mandatario para tu compañía, aparece al principio de la lista con el nombre del organismo, la leyenda «Creado por el organismo» y «Solo lectura»: no se puede editar ni eliminar, y no muestra documento ni correo. Encima de la lista verás el aviso «Para <organismo> ya hay un mandatario. Prevalece el del organismo, así que la compañía no puede configurar otro.». Cuando algún organismo ya creó el mandatario, «Nuevo mandatario» queda deshabilitado y se explica el motivo; al editar un mandatario tuyo, ese organismo no se puede agregar. Los mandatarios que ya habías registrado no se borran. Si en ese organismo firma otra persona, la fila lo explica: la causa (por ejemplo, «su firma guardada no está vigente») y el nombre de quien firma.",
          "Mandatario de FLIT: si FLIT asignó su mandatario a tu compañía, aparece de primero en la lista con la leyenda «Mandatario de FLIT», su estado en «Validación» y «Solo lectura»: no se puede editar, eliminar, reenviar ni asociar. En «Organismos» se lee, por cada organismo, si ya firma. Mientras su validación de identidad no esté aprobada y vigente dice «Aún no firma» y quién sigue firmando. En un mandato institucional o abierto no reemplaza a nadie. Si la consulta falla, «Reintentar» la repite; sin asignación no aparece la fila.",
          "Encontrar un mandatario: encima de la lista hay un buscador por nombre o documento y un embudo en el encabezado de columnas como Mandatario, Documento, Modelo, Vigencia, Validación y Organismos. Si ningún mandatario cumple, verás «Ningún registro coincide con los filtros» y «Limpiar filtros».",
          "Desactivar, reactivar y eliminar: en cada fila tienes los iconos de editar, desactivar (o reactivar si está inactivo) y eliminar. Antes de desactivar o eliminar, el sistema revisa qué afecta. Si es el único mandatario activo de una compañía en un organismo, o es un default, el diálogo lista las compañías y organismos que quedarían sin mandatario y pide que confirmes; los trámites radicados sin aprobar se reasignan con la prelación (mandatario propio, asociado de otra compañía o default del organismo) y, si no queda nadie, el organismo decide al aprobar. Sin impacto basta una confirmación corta. Eliminar conserva el historial. Al terminar te dice cuántos trámites se reasignaron y cuántos quedan para el organismo. Reactivar no desplaza al mandatario que ya esté vigente: si hubo otro activo, el vínculo queda inactivo y se te avisa. Si el servidor responde «No tienes permiso», la fila no cambia. Persona jurídica y Formato en blanco no tienen vigencia y muestran un guion. Un mandatario eliminado no aparece.",
          "Compañías asociadas: el formulario se abre como una ventana (modal) por pasos (¿Quién firma?, Datos, ¿Cómo firma?, Vigencia y Dónde aplica) con un resumen que se actualiza mientras lo llenas. En «Dónde aplica», si tu compañía tiene compañías hijas, las ves completas, sin páginas: escribe en el buscador parte del nombre o del NIT para filtrar, marca las que quieras (quedan como chips con una «x» para quitarlas y un contador), y usa «Seleccionar las filtradas» o «Limpiar» para marcar o quitar varias de una vez. El Super Admin, en esta misma ficha, ve exactamente esas hijas y no el directorio completo de FLIT. Es opcional: sin marcar ninguna, el mandatario aplica solo a tu compañía. Si una compañía que ya estaba asociada dejó de ser hija, no vuelve a aparecer para marcarla: queda como chip y el formulario dice «BANCOLOMBIA ya no es hija de esta compañía. Quítala para poder guardar.» (con el nombre de esa compañía). Hasta quitarla no se puede guardar. Los organismos funcionan igual: con ocho o menos se muestran como chips que activas con un clic, y con más aparece el buscador. Si no tienes compañías hijas no hay lista y el formulario dice «Este mandatario aplica solo a su compañía». Ya no aparecen las empresas de los Representantes Legales.",
        ],
        callouts: [
          {
            variant: "warning",
            text: "Si falta la forma de firma, eliges Baúl de firmas sin escoger una firma, o el rango no tiene fechas o el fin es anterior al inicio, el error aparece junto al campo y no se guarda hasta corregirlo. Si cambias una Persona natural a Persona jurídica o Formato en blanco, el formulario te avisa que se descartan la forma de firma y la vigencia.",
          },
        ],
      },
      {
        id: "firma-mandatario",
        title: "3. Cómo firma el mandatario el contrato de mandato",
        paragraphs: [
          "Cómo sale el recuadro del mandatario en el contrato depende de dos cosas: el modelo, que eliges al registrar al mandatario, y el tipo de mandato, que fija Plataforma para cada compañía y organismo; por defecto es «Mandatario de la compañía». Con ese tipo, los datos del mandatario van en el cuerpo del contrato de mandato y el recuadro sale según el modelo, salvo que la configuración de mandato del organismo disponga otra cosa.",
          "Persona natural: el recuadro lleva la firma así: con Baúl de firmas, la imagen de la firma del baúl con su vigencia y código hash; con Validación de identidad, el trazo de la firma que hizo al validar su identidad con el mismo sello que el mandante: documento, UUID, firma y fecha de aprobación (y, si su vigencia es por rango, la fecha en que vence). Si su validación no está aprobada o está fuera de vigencia, el recuadro queda «Sin firmar».",
          "Persona jurídica: no tiene firma personal, así que el recuadro sale «Sin firmar», con la línea para firmar a mano y los datos de la entidad. Si en el baúl de firmas hay una firma vigente registrada con el NIT de la entidad, esa firma se estampa.",
          "Formato en blanco: el recuadro sale «Sin firmar», con la línea para firmar a mano y el documento en blanco.",
          "Si Plataforma fijó otro tipo de mandato para tu compañía en ese organismo, el modelo no cambia el resultado. Con «Institucional (organismo)», el contrato no lleva recuadro del mandatario y firma solo el mandante; el cuerpo nombra al organismo o a su unión temporal con su nombre y NIT si el formato de contrato los incluye; si no, esos datos quedan en blanco. Con «Abierto (sin mandatario)», nombre, documento y firma quedan en líneas en blanco, en el cuerpo y en el recuadro, para llenarse a mano; si el organismo tiene datos institucionales, pueden aparecer en el contrato. El recuadro también lleva la marca «Sin firmar».",
        ],
      },
    ],
  },
  {
    slug: "3-admin-company/3-red-de-clientes",
    title: "Red de clientes (Concesión y Marca Blanca)",
    audience: "Admin de Compañía",
    sectionId: "admin-company",
    keywords: [
      "desactivar varias hijas",
      "desactivar seleccionadas",
      "red de clientes",
      "concesion",
      "marca blanca",
      "cabeza de red",
      "cabeza de grupo",
      "clientes hijos",
      "compania hija",
      "alcance",
      "toda la red",
      "mi compania",
      "solo consulta",
      "vincular cliente",
      "crear cliente",
      "agregar cliente a la red",
      "activar cliente",
      "desactivar cliente",
      "invitar usuario",
      "usuario ya creado",
      "correo duplicado",
      "administrar cliente",
      "equipo flit",
    ],
    summary:
      "Qué puede hacer la cabeza de una red con sus clientes: agregarlos, activarlos o desactivarlos, invitar usuarios y administrarlos, y consultar sus trámites y reportes.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es una cabeza de red",
        paragraphs: [
          "Una Concesión o una Marca Blanca es una compañía con clientes «hijos». Los hijos operan como cualquier compañía (crean sus usuarios y radican) y heredan los organismos de tránsito de la cabeza. La cabeza ve los trámites y las estadísticas de sus hijos en modo consulta; un hijo no ve nada de la cabeza ni de sus hermanos.",
          "En la Concesión, los organismos y los clientes los asocia FLIT (Super Admin). En la Marca Blanca, la cabeza gestiona sus clientes y además su propia marca y dominio (ver «Marca y dominio de la red»).",
        ],
      },
      {
        id: "panel",
        title: "2. Píldora «Red de clientes»",
        paragraphs: ["Administración → Red de clientes (solo cabezas de red):"],
        bullets: [
          "Agregar cliente a la red: razón social, NIT y tipo de compañía. El código lo asigna el sistema (COMP-XXXX). Nace vinculado a tu red.",
          "Activar / Desactivar cliente, con confirmación. El interruptor de la fila (el mismo de la lista de compañías) desactiva si está encendido y reactiva si está apagado. Para hacerlo con varias a la vez, marca sus casillas (activas e inactivas; la del encabezado marca la página) y pulsa «Desactivar seleccionadas» o «Activar seleccionadas»: confirmas una sola vez con la lista de nombres. Cambian todas o, si algo falla, ninguna. Mientras el cliente está inactivo, sus usuarios no pueden iniciar sesión; al reactivarlo entran otra vez, con los mismos roles.",
          "Si invitaste a un usuario de un cliente con el rol equivocado, en la pestaña Usuarios de su ficha abre «Acciones» → «Corregir rol» mientras la invitación siga pendiente.",
          "Encontrar un cliente: la tabla del Panel de red no tiene filtros arriba: usa el embudo del encabezado de cada columna (Cliente, NIT, Tipo, Estado y la fecha de vinculación).",
          "Invitar usuario a un cliente: eliges el cliente como destino y el rol (Administrador de compañía, Radicador, Gestor, Documentador, Validador u Operario full).",
          "Cada correo corresponde a un solo usuario en toda la plataforma, sin importar la compañía ni las mayúsculas (Juan@empresa.com y juan@empresa.com son el mismo). El correo se guarda siempre en minúsculas. Si ya existe un usuario con ese correo, o ya hay una invitación pendiente para él en cualquier compañía, la invitación no se crea, ves «El usuario ya se encuentra previamente creado» y el campo de correo queda marcado en rojo; corrige el correo para continuar.",
          "Administrar un cliente: abre su ficha para gestionar sus Representantes legales y Mandatarios (y sus Usuarios), con un aviso de que estás en un cliente de tu red.",
        ],
        callouts: [
          {
            variant: "info",
            text: "Vincular una compañía ya existente a tu red o desvincularla no está en este panel: eso lo hace el equipo FLIT.",
          },
        ],
      },
      {
        id: "alcance",
        title: "3. Alcance en Trámites y Reportes",
        paragraphs: [
          "En Trámites y en Reportes verás el selector «Alcance»: Mi compañía, Toda la red o un cliente concreto. La elección se guarda por usuario. Con la red activa, las filas ajenas llevan el distintivo «Red» y la etiqueta «Solo consulta»: puedes abrir el detalle y ver el estado documental, pero no radicar, editar ni descargar documentos. DR. FLIT también busca en el alcance elegido.",
        ],
        callouts: [
          {
            variant: "info",
            text: "El alcance de red es exclusivo del Administrador de la cabeza. Un radicador u operador de la cabeza ve solo su compañía, sin selector.",
          },
        ],
      },
    ],
  },
  {
    slug: "3-admin-company/4-marca-y-dominio",
    title: "Marca y dominio de la red (Marca Blanca)",
    audience: "Admin de Compañía",
    sectionId: "admin-company",
    keywords: [
      "marca blanca",
      "marca",
      "logotipo",
      "colores",
      "identidad de marca",
      "publicar marca",
      "dominio",
      "dominio propio",
      "registro txt",
      "dns",
      "certificado",
      "correo con marca",
      "solo lectura",
      "comprobar dominio",
      "registrar dominio",
    ],
    summary:
      "Cómo una cabeza Marca Blanca configura su identidad visual (logotipo, colores, nombre) y consulta el estado de su dominio propio, y qué heredan sus clientes.",
    blocks: [
      {
        id: "configurador",
        title: "1. Configurador de marca",
        paragraphs: [
          "Solo si tu compañía es cabeza Marca Blanca: en Administración → Red de clientes, la pestaña «Identidad de marca» (junto a «Clientes hijos») tiene el configurador de marca. Ahí defines logotipo, color principal, color secundario, color de texto y el nombre visible en el acceso y en el correo. La previsualización muestra la pantalla de acceso, la cabecera de la aplicación y una muestra de correo con el tema aplicado.",
        ],
        bullets: [
          "«Guardar borrador» conserva el trabajo sin afectar a nadie.",
          "«Publicar identidad de marca» aplica la marca a tu red: el servidor valida logotipo, paleta, contraste y nombre; solo publica una marca completa.",
          "Tus clientes heredan la marca publicada; el modo oscuro se deriva automáticamente. Si algo falla, la plataforma cae al respaldo FLIT, nunca a una pantalla rota.",
        ],
      },
      {
        id: "dominio",
        title: "2. Dominio de la red",
        paragraphs: [
          "En la misma pestaña «Identidad de marca», debajo del configurador, ves el panel «Dominio de la red»: el estado del dominio propio desde el que tu red accede y recibe comunicaciones, y el botón «Comprobar ahora» para volver a validar el registro TXT en tu DNS. Aquí es de solo lectura: registrar el dominio por primera vez, cambiarlo o retirarlo lo hace el equipo FLIT.",
        ],
        bullets: [
          "Estados: Pendiente de comprobación → Verificado → Activo. Un fallo muestra el motivo (TXT no encontrado o con valor distinto) y, mientras corre el plazo de gracia, el dominio sigue operando.",
          "Con el dominio activo, la pantalla de acceso, la recuperación de contraseña y los enlaces de invitación de tu red usan tu dominio; el certificado se emite y renueva automáticamente.",
          "El correo sale con el nombre de tu marca como remitente visible y el tema de la red en cabecera y pie.",
        ],
        callouts: [
          {
            variant: "info",
            text: "¿Necesitas registrar un dominio nuevo, cambiarlo o retirarlo? Pídeselo al equipo FLIT desde Ayuda → Soporte; tú puedes seguir el estado y comprobarlo, pero el alta y los cambios son suyos.",
          },
        ],
      },
    ],
  },
  {
    slug: "3-admin-company/5-generacion-documental",
    title: "Generación documental sin trámite",
    audience: "Admin de Compañía",
    sectionId: "admin-company",
    keywords: [
      "generacion documental",
      "certificado rues",
      "rues",
      "transferencia de dominio",
      "documento de transferencia",
      "carga masiva documentos",
      "historial de documentos",
      "leasing",
      "dacion en pago",
      "modulo habilitado",
      "permiso del modulo",
    ],
    summary:
      "Emitir Certificados RUES y documentos privados de transferencia de dominio sin abrir un trámite, por unidad o por lote, y consultar lo generado.",
    blocks: [
      {
        id: "que-es",
        title: "1. Qué es",
        paragraphs: [
          "Píldora «Generación documental» del dock, visible solo si tu rol tiene habilitado este módulo (no todo Admin de Compañía lo ve por defecto: si te falta, pídeselo al equipo FLIT). Emite documentos que normalmente nacen dentro de un trámite, pero aquí sin abrirlo, con los datos consultados en línea.",
        ],
      },
      {
        id: "pestanas",
        title: "2. Pestañas",
        paragraphs: [],
        bullets: [
          "Certificado RUES: consulta el NIT y emite el certificado.",
          "Transferencia: consulta la placa en el RUNT y emite el documento privado de transferencia de dominio. Eliges la causal (A traspaso ordinario, B transferencia unilateral de leasing, C entidad financiera a un tercero; dación en pago y contraprestación no monetaria), quién asume el impuesto sobre vehículos, la retención en la fuente y los derechos del trámite, y datos de firma (ciudad, representante legal).",
          "Carga masiva: sube un lote y sigue el avance en vivo (se actualiza cada 4 segundos); descarga los documentos que sí salieron y revisa el detalle de cada fila.",
          "Historial: todo lo generado por tu compañía con tipo, escenario, usuario, fecha y resultado.",
        ],
      },
    ],
  },
];
