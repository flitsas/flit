using Flit.Impuestos.Api.Infraestructura.Pdf;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Aprovisionamiento;

namespace Flit.Impuestos.Api.Modulos.Backoffice;

/// <summary>
/// Feature B (Oleada 4) — PDF del aprovisionamiento de una compañía (pantalla <c>DetalleAprovisionamiento</c> del back-office).
/// <para>
/// MISMO grupo que la pantalla (<see cref="PoliticaBackoffice"/>, sin caché), MISMO permiso (<c>BackofficeVer</c>), MISMA empresa
/// explícita con su lectura auditada (<c>ConEmpresaExplicita</c>; la empresa sale de <see cref="EmpresaExplicita.De"/>, nunca de
/// releer la ruta) y la MISMA lectura (<see cref="LecturaEntreEmpresas.AprovisionamientoAsync"/>): sin Impuestos → 404 H-2.
/// </para>
/// <para>
/// LISTA BLANCA: estado, motivo, acción y actor por diccionario, con textos que no nombran la tecnología (la pantalla dice
/// «proveedor», «webhook» y «API key»). Un motivo registrado que no está en la lista → <see cref="DocumentoPdfTexto.MotivoNoMostrable"/>.
/// NUNCA el detalle crudo del motivo (<c>MotivoDetalle</c>), credenciales ni claves, ni el actor como persona (solo su tipo).
/// </para>
/// </summary>
internal static class AprovisionamientoPdf
{
    public const string Ruta = "/{tenantId}/aprovisionamiento/pdf";

    internal static readonly IReadOnlyDictionary<string, string> Estado = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PENDIENTE"] = "Pendiente",
        ["LISTO"] = "Listo",
        ["LISTO_SIN_WEBHOOK"] = "Listo (resultados por consulta periódica)",
        ["ERROR"] = "Error",
        ["INCIERTO"] = "Incierto",
        ["REQUIERE_CREDENCIALES"] = "Requiere credenciales",
        ["REQUIERE_REVISION_NIT"] = "Requiere revisión del NIT",
        ["SUSPENDIDO"] = "Suspendido",
    };

    /// <summary>
    /// Exactamente los motivos que la pantalla expone (<see cref="EmpresasBackofficeEndpoints.MotivosDelContrato"/>, HARRY): un código
    /// fuera de ese contrato la pantalla lo oculta, y aquí sale como «no se puede mostrar».
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> Motivo = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["REINTENTO_PROGRAMADO"] = "No se pudo contactar el servicio de liquidación; se reintentará automáticamente.",
        ["SIN_WEBHOOK_SECRET"] = "Falta la clave de firma: los resultados se consultan periódicamente.",
        ["ALTA_DATOS_RECHAZADOS"] = "El servicio de liquidación rechazó los datos del alta de la compañía.",
        ["RAZON_SOCIAL_LARGA"] = "La razón social supera los 200 caracteres admitidos.",
        ["AMBIENTE_NO_CONFIGURADO"] = "El servicio de liquidación no está configurado en este ambiente.",
        ["PROVEEDOR_INALCANZABLE"] = "No se pudo contactar el servicio de liquidación después de varios intentos.",
        ["ALTA_SIN_CONFIRMAR"] = "El alta no quedó confirmada: puede haberse recibido. Reintenta para verificar.",
        ["EMPRESA_YA_REGISTRADA"] = "La compañía ya estaba registrada en el servicio de liquidación: hay que cargar credenciales nuevas.",
        ["CREDENCIAL_RECHAZADA"] = "La credencial de la compañía fue rechazada: carga credenciales nuevas en Impuestos.",
        ["NIT_AUSENTE"] = "La compañía no tiene NIT.",
        ["NIT_AMBIGUO"] = "No se puede separar el dígito de verificación del NIT.",
        ["NIT_IGUAL_A_CABEZA"] = "El NIT es el mismo de su compañía cabeza.",
        ["PRODUCTO_DESACTIVADO"] = "Impuestos está desactivado para la compañía.",
    };

    internal static readonly IReadOnlyDictionary<string, string> Accion = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["REINTENTAR"] = "Reintentar el aprovisionamiento",
        ["CARGAR_CREDENCIALES"] = "Cargar credenciales",
        ["CORREGIR_NIT"] = "Corregir el NIT",
    };

    internal static readonly IReadOnlyDictionary<string, string> Actor = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SISTEMA"] = "Sistema", ["SUPER_ADMIN"] = "Super Admin", ["PLATAFORMA"] = "Plataforma",
    };

    internal const string ModoRespaldo = "Respaldo de firma: los resultados llegan por consulta mientras se revisa la clave de firma.";

    public static void Map(RouteGroupBuilder empresas) =>
        empresas.MapGet(Ruta, DescargarAsync).RequirePermiso(Permisos.BackofficeVer)
            .ConEmpresaExplicita(EmpresasBackofficeEndpoints.RecursoAprovisionamiento).DescargaSegura()
            .WithName("DescargarAprovisionamientoBackofficeImpuestosPdf");

    private static Task<IResult> DescargarAsync(
        HttpContext http, LecturaEntreEmpresas lectura, AmbitoDeLaEmpresa ambito, IDocumentoPdfGenerador generador, ILoggerFactory loggers,
        CancellationToken ct) =>
        DocumentoPdfRespuestas.EjecutarAsync(
            async () =>
            {
                var empresa = EmpresaExplicita.De(http);
                var leido = await lectura.AprovisionamientoAsync(empresa, ct).ConfigureAwait(false)
                    ?? throw Configuracion.ErroresConfiguracion.NoEncontrada();
                if (leido.Historial.Count > DocumentoPdfRespuestas.TopeFilas)
                    throw new DocumentoPdfDemasiadoGrandeException();
                var identificada = await ambito.IdentificarAsync(empresa, ct).ConfigureAwait(false);
                return (Mapear(leido.Fila, leido.Historial, identificada), NombreArchivo(empresa));
            },
            generador, DocumentoPdfMensajes.AprovisionamientoFallo, DocumentoPdfMensajes.AprovisionamientoFuera,
            loggers.CreateLogger("AprovisionamientoPdf"), ct);

    public static string NombreArchivo(Guid empresa) => $"aprovisionamiento-{DocumentoPdfRespuestas.Corto(empresa)}";

    public static DocumentoPdf Mapear(AprovisionamientoEmpresa fila, IReadOnlyList<HistorialAprovisionamiento> historial, EmpresaIdentificadaDto empresa)
    {
        ArgumentNullException.ThrowIfNull(fila);
        ArgumentNullException.ThrowIfNull(historial);
        ArgumentNullException.ThrowIfNull(empresa);
        var ficha = new List<CampoFicha>();
        // El NIT es dato de la empresa y la pantalla del back-office lo muestra (JULES): sale en claro.
        DocumentoPdfTexto.Campo(ficha, "Compañía", PdfSaneo.Limpio(empresa.Nombre), 2);
        DocumentoPdfTexto.Campo(ficha, "NIT", empresa.Nit);
        DocumentoPdfTexto.Campo(ficha, "Estado", EstadoDe(fila.Estado));
        DocumentoPdfTexto.Campo(ficha, "Firma confirmada", fila.FirmaConfirmada ? "Sí" : "No");
        DocumentoPdfTexto.Campo(ficha, "Actualizado", FechaColombia.FechaHora(fila.ActualizadoEn));
        DocumentoPdfTexto.Campo(ficha, "Motivo", MotivoDe(fila.MotivoCodigo), 3);
        DocumentoPdfTexto.Campo(ficha, "Acción pendiente", EmpresasBackofficeEndpoints.Accion(fila.Estado) is { } a ? DocumentoPdfTexto.DeListaBlanca(Accion, a) : null, 3);
        if (fila.ModoRespaldoFirma)
            DocumentoPdfTexto.Campo(ficha, "Modo de firma", ModoRespaldo, 3);

        // La pantalla lista del más reciente al más antiguo; la línea de tiempo va del más antiguo al más reciente.
        var tarjetas = historial.OrderBy(h => h.En).ThenBy(h => h.Id).Select(Tarjeta).ToList();
        return new DocumentoPdf("Impuestos vehiculares · Back-office", "Aprovisionamiento de la compañía",
            $"Compañía {DocumentoPdfRespuestas.Corto(empresa.Id)}", ficha,
            [new SeccionLinea("Historial", tarjetas, "Sin cambios registrados.")]);
    }

    internal static TarjetaPdf Tarjeta(HistorialAprovisionamiento h)
    {
        var hacia = EstadoDe(h.Hacia);
        var campos = new List<CampoTarjeta>();
        DocumentoPdfTexto.Campo(campos, "Fecha", FechaColombia.FechaHora(h.En));
        DocumentoPdfTexto.Campo(campos, "De", h.Desde is { } desde ? EstadoDe(desde) : "Sin estado previo");
        DocumentoPdfTexto.Campo(campos, "A", hacia);
        DocumentoPdfTexto.Campo(campos, "Motivo", MotivoDe(h.MotivoCodigo));
        DocumentoPdfTexto.Campo(campos, "Por", DocumentoPdfTexto.DeListaBlanca(Actor, h.ActorTipo) ?? "Sistema");
        var alerta = h.Hacia is EstadoAprovisionamiento.Error or EstadoAprovisionamiento.Incierto or EstadoAprovisionamiento.RequiereCredenciales
            or EstadoAprovisionamiento.RequiereRevisionNit or EstadoAprovisionamiento.Suspendido;
        return new TarjetaPdf($"Pasó a «{hacia}»", campos, null, false, alerta ? "#bd3a00" : "#557eff");
    }

    internal static string EstadoDe(EstadoAprovisionamiento estado) =>
        DocumentoPdfTexto.DeListaBlanca(Estado, CodigosDeEnum.Codigo(estado)) ?? "Sin clasificar";

    /// <summary>Sin motivo → nada; motivo de la lista → su texto; motivo registrado fuera de la lista → «no se puede mostrar».</summary>
    internal static string? MotivoDe(string? codigo) =>
        DocumentoPdfTexto.Presente(codigo) is not { } c ? null : DocumentoPdfTexto.DeListaBlanca(Motivo, c) ?? DocumentoPdfTexto.MotivoNoMostrable;
}
