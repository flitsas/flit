using System.Text.Json;
using Flit.Diagnostico.Api.Modulos.Configuracion;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Configuracion;
using Flit.Diagnostico.Domain.Diagnosticos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Carga;

/// <summary>
/// <c>GET /plantilla</c> y <c>POST /diagnosticos/{id}/carga</c> (HU #13749, F02-H4, plan §6.1, MOD02), con el permiso
/// <c>diagnostico.diagnosticos.crear</c>. La carga recibe un multipart con el campo <see cref="CampoArchivo"/> y devuelve el
/// <see cref="ResumenValidacionDto"/> sin guardar filas ni llamar a fuentes externas: el lote se confirma en F02-H5. Solo
/// en CREADO (409 <see cref="ServicioCabecera.CodigoNoEditable"/>); una cabecera de otra compañía responde 404. El análisis
/// usa la copia de configuración de la cabecera (límite y estimado), no la de hoy. Tope de tamaño configurable en
/// <see cref="ClaveTamanoMaximo"/> (413). Los logs solo llevan conteos: el contenido de las filas nunca se escribe.
/// </summary>
internal static partial class CargaEndpoints
{
    public const string RutaPlantilla = "/plantilla";
    public const string RutaCarga = DiagnosticosEndpoints.Ruta + "/{id:guid}/carga";
    /// <summary>Analiza el archivo sin cabecera persistida (HU #14872 H-07a).</summary>
    public const string RutaPrevisualizar = "/carga/previsualizar";
    public const string RutaPrevisualizarValidarFilas = "/carga/previsualizar/validar-filas";
    public const string CampoArchivo = "archivo";
    public const string CampoCabecera = "cabecera";
    public const string CodigoCabeceraRequerida = "CABECERA_REQUERIDA";
    public const string ClaveTamanoMaximo = "Diagnostico:Carga:TamanoMaximoBytes";
    public const long TamanoMaximoPorDefecto = 5L * 1024 * 1024;
    public const string CodigoArchivoRequerido = "ARCHIVO_REQUERIDO";
    public const string CodigoArchivoDemasiadoGrande = "ARCHIVO_DEMASIADO_GRANDE";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet(RutaPlantilla, () => Results.File(PlantillaCarga.Generar(), PlantillaCarga.ContentType, PlantillaCarga.NombreArchivo))
            .RequirePermiso(Permisos.DiagnosticosCrear).WithName("DescargarPlantillaDiagnostico");
        api.MapPost(RutaCarga, Analizar).RequirePermiso(Permisos.DiagnosticosCrear).DisableAntiforgery().WithName("AnalizarCargaDiagnostico");
        api.MapPost(RutaPrevisualizar, Previsualizar).RequirePermiso(Permisos.DiagnosticosCrear).DisableAntiforgery()
            .WithName("PrevisualizarCargaDiagnostico");
        api.MapPost(RutaPrevisualizarValidarFilas, PrevisualizarValidarFilas).RequirePermiso(Permisos.DiagnosticosCrear)
            .WithName("PrevisualizarValidarFilasCargaDiagnostico");
    }

    private static async Task<IResult> Analizar(
        Guid id, HttpRequest peticion, DiagnosticoDb db, UsuarioActual usuario, IConfiguration configuracion, ILoggerFactory logs, CancellationToken ct)
    {
        usuario.EmpresaPropia();
        var cabecera = await db.Set<CabeceraDiagnostico>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("El diagnóstico");
        if (cabecera.Estado != EstadoDiagnostico.Creado)
            throw ReglaException.Conflicto(ServicioCabecera.CodigoNoEditable, "El diagnóstico ya se lanzó: no admite una carga nueva.");

        var (tabla, _) = await LeerArchivoAsync(peticion, configuracion, ct).ConfigureAwait(false);
        var resumen = AnalizadorCarga.Analizar(tabla, Parametros(cabecera));
        var registro = logs.CreateLogger(typeof(CargaEndpoints).FullName!);
        CargaAnalizada(registro, cabecera.Id, resumen.TotalFilas, resumen.Validos, resumen.Erroneos, resumen.Duplicados);
        return Results.Ok(resumen);
    }

    /// <summary>
    /// Lee el archivo del multipart (campo <see cref="CampoArchivo"/>) con las reglas de la carga: sin archivo 422
    /// <see cref="CodigoArchivoRequerido"/>, por encima de <see cref="ClaveTamanoMaximo"/> 413 y el formato de
    /// <see cref="FormatoCarga"/> (.xls 422, otro 415). También lo usa la confirmación del lote (HU #13751, «Reenviar el
    /// archivo»), que necesita además el resto del formulario.
    /// </summary>
    internal static async Task<(TablaCarga Tabla, IFormCollection Formulario)> LeerArchivoAsync(
        HttpRequest peticion, IConfiguration configuracion, CancellationToken ct)
    {
        var formulario = peticion.HasFormContentType ? await peticion.ReadFormAsync(ct).ConfigureAwait(false) : null;
        var archivo = formulario?.Files.GetFile(CampoArchivo);
        if (formulario is null || archivo is null || archivo.Length == 0)
            throw new ReglaException(CodigoArchivoRequerido, $"Adjunte el archivo de carga (.xlsx o .csv) en el campo «{CampoArchivo}».") { Campo = CampoArchivo };
        var maximo = configuracion.GetValue(ClaveTamanoMaximo, TamanoMaximoPorDefecto);
        if (archivo.Length > maximo)
        {
            throw new ReglaException(CodigoArchivoDemasiadoGrande,
                $"El archivo pesa más de {maximo / 1024} KB: divídalo en varios archivos y vuelva a subirlos.", StatusCodes.Status413PayloadTooLarge);
        }

        byte[] contenido;
        await using (var flujo = archivo.OpenReadStream())
        using (var copia = new MemoryStream((int)archivo.Length))
        {
            await flujo.CopyToAsync(copia, ct).ConfigureAwait(false);
            contenido = copia.ToArray();
        }

        return (FormatoCarga.Leer(archivo.FileName, contenido), formulario);
    }

    /// <summary>
    /// Alcance de la cabecera y, de su copia de configuración, el límite por lote y si el estimado se muestra antes de lanzar
    /// (también lo usan validar-filas y la confirmación del lote, HU #13751).
    /// </summary>
    internal static ParametrosAnalisis Parametros(CabeceraDiagnostico cabecera)
    {
        using var copia = JsonDocument.Parse(cabecera.Configuracion);
        var raiz = copia.RootElement;
        var limite = raiz.TryGetProperty(ServicioConfiguracion.CampoLimiteVehiculosLote, out var l) && l.TryGetInt32(out var valor)
            ? valor
            : new ConfiguracionEmpresa().LimiteVehiculosLote;
        var mostrar = raiz.TryGetProperty(ServicioConfiguracion.CampoEstimadoConsultas, out var e)
            && CodigosDeEnum.TryLeer<EstimadoConsultas>(e.GetString(), out var estimado)
            && estimado == EstimadoConsultas.AntesDeLanzar;
        return new ParametrosAnalisis(cabecera.Alcance, limite, mostrar);
    }

    private static async Task<IResult> Previsualizar(
        HttpRequest peticion, ServicioConfiguracion configuracion, UsuarioActual usuario, IConfiguration opciones, ILoggerFactory logs, CancellationToken ct)
    {
        usuario.EmpresaPropia();
        var (tabla, formulario) = await LeerArchivoAsync(peticion, opciones, ct).ConfigureAwait(false);
        var parametros = await ParametrosPendientesAsync(formulario, configuracion, ct).ConfigureAwait(false);
        var resumen = AnalizadorCarga.Analizar(tabla, parametros);
        var registro = logs.CreateLogger(typeof(CargaEndpoints).FullName!);
        CargaPrevisualizada(registro, resumen.TotalFilas, resumen.Validos, resumen.Erroneos, resumen.Duplicados);
        return Results.Ok(resumen);
    }

    private static async Task<IResult> PrevisualizarValidarFilas(
        PrevisualizarValidarFilasDto cuerpo, ServicioConfiguracion configuracion, UsuarioActual usuario, ILoggerFactory logs, CancellationToken ct)
    {
        usuario.EmpresaPropia();
        var filas = cuerpo?.Filas ?? [];
        var parametros = await ParametrosPendientesAsync(cuerpo?.Cabecera, configuracion, ct).ConfigureAwait(false);
        var tabla = new TablaCarga(
            [PlantillaCarga.ColumnaIdentificador, PlantillaCarga.ColumnaTipoDocumento, PlantillaCarga.ColumnaDocumento],
            [.. filas.Select((f, i) => VehiculosEndpoints.FilaLeida(f, i))]);
        var resumen = AnalizadorCarga.Analizar(tabla, parametros);
        var registro = logs.CreateLogger(typeof(CargaEndpoints).FullName!);
        FilasPrevisualizadasRevalidadas(registro, resumen.TotalFilas, resumen.Validos, resumen.Erroneos);
        return Results.Ok(resumen);
    }

    internal static Task<ParametrosAnalisis> ParametrosPendientesAsync(
        IFormCollection formulario, ServicioConfiguracion configuracion, CancellationToken ct) =>
        ParametrosPendientesAsync(LeerCabeceraPendiente(formulario[CampoCabecera].FirstOrDefault()), configuracion, ct);

    internal static async Task<ParametrosAnalisis> ParametrosPendientesAsync(
        CabeceraEntradaDto? entrada, ServicioConfiguracion configuracion, CancellationToken ct)
    {
        var alcance = ServicioCabecera.LeerAlcance((entrada ?? throw CabeceraPendienteInvalida()).Alcance);
        var vigente = await configuracion.VigenteAsync(ct).ConfigureAwait(false);
        var mostrar = vigente.EstimadoConsultas == EstimadoConsultas.AntesDeLanzar;
        return new ParametrosAnalisis([.. alcance.Fuentes], vigente.LimiteVehiculosLote, mostrar);
    }

    internal static CabeceraEntradaDto LeerCabeceraPendiente(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ReglaException(CodigoCabeceraRequerida, $"Envíe los parámetros del diagnóstico en el campo «{CampoCabecera}» (JSON).") { Campo = CampoCabecera };
        try
        {
            return JsonSerializer.Deserialize<CabeceraEntradaDto>(json, JsonSerializerOptions.Web) ?? throw CabeceraPendienteInvalida();
        }
        catch (JsonException)
        {
            throw CabeceraPendienteInvalida();
        }
    }

    private static ReglaException CabeceraPendienteInvalida() =>
        new(CodigoCabeceraRequerida, $"El campo «{CampoCabecera}» no es un JSON válido de cabecera.") { Campo = CampoCabecera };

    [LoggerMessage(EventId = 148723, Level = LogLevel.Information,
        Message = "Carga previsualizada: {Filas} filas, {Validas} válidas, {Erroneas} erróneas, {Duplicadas} duplicadas")]
    private static partial void CargaPrevisualizada(ILogger logger, int filas, int validas, int erroneas, int duplicadas);

    [LoggerMessage(EventId = 148724, Level = LogLevel.Information,
        Message = "Filas previsualizadas revalidadas: {Filas} filas, {Validas} válidas, {Erroneas} erróneas")]
    private static partial void FilasPrevisualizadasRevalidadas(ILogger logger, int filas, int validas, int erroneas);

    [LoggerMessage(EventId = 13749, Level = LogLevel.Information,
        Message = "Carga analizada del diagnóstico {DiagnosticoId}: {Filas} filas, {Validas} válidas, {Erroneas} erróneas, {Duplicadas} duplicadas")]
    private static partial void CargaAnalizada(ILogger logger, Guid diagnosticoId, int filas, int validas, int erroneas, int duplicadas);
}
