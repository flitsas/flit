using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Carga;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Liquidaciones;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>
/// Rutas de pagos del libro mayor (HU #14959 E8; impuestos.v1.yaml 1.4.0): registrar, anular, plantilla e importación. Permiso
/// <c>impuestos.gerencial.pagos.registrar</c>; el Super Admin escribe sobre la compañía de <c>?empresa</c>. El historial de pagos de
/// una obligación (D21) solo pide <c>impuestos.gerencial.ver</c>; la lectura del Super Admin queda auditada (recurso <c>gerencial</c>).
/// </summary>
/// <example>
/// <code>
/// PagosEndpoints.Map(api);
/// </code>
/// </example>
internal static class PagosEndpoints
{
    public const string ContentTypeXlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/gerencial");
        g.MapPost("/obligaciones/{obligacionId:guid}/pagos", RegistrarAsync).RequirePermiso(Permisos.GerencialPagosRegistrar).CuerpoAcotado().WithName("RegistrarPagoObligacion");
        g.MapGet("/obligaciones/{obligacionId:guid}/pagos", ListarAsync).RequirePermiso(Permisos.GerencialVer).SinCacheEnRespuesta().WithName("ListarPagosObligacion");
        g.MapPost("/pagos/{pagoId:guid}/anular", AnularAsync).RequirePermiso(Permisos.GerencialPagosRegistrar).WithName("AnularPagoObligacion");
        g.MapGet("/pagos/plantilla", () => Results.File(Plantilla(), ContentTypeXlsx, "plantilla-pagos-impuestos.xlsx"))
            .RequirePermiso(Permisos.GerencialPagosRegistrar).WithName("DescargarPlantillaPagos");
        g.MapPost("/pagos/importacion/analizar", (HttpContext http, UsuarioActual u, ServicioConfiguracion c, AmbitoDeLaEmpresa a, ServicioPagos s, INombreActor n, CancellationToken ct) =>
            ImportarAsync(http, u, c, a, s, n, registrar: false, ct)).RequirePermiso(Permisos.GerencialPagosRegistrar).WithName("AnalizarImportacionPagos");
        g.MapPost("/pagos/importacion", (HttpContext http, UsuarioActual u, ServicioConfiguracion c, AmbitoDeLaEmpresa a, ServicioPagos s, INombreActor n, CancellationToken ct) =>
            ImportarAsync(http, u, c, a, s, n, registrar: true, ct)).RequirePermiso(Permisos.GerencialPagosRegistrar).WithName("ConfirmarImportacionPagos");
    }

    private static async Task<IResult> RegistrarAsync(
        Guid obligacionId, PagoEntradaDto? entrada, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        ServicioPagos pagos, INombreActor nombres, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        var pago = await pagos.RegistrarAsync(empresa, obligacionId, entrada ?? new PagoEntradaDto(null, null, null), FuentesPago.Manual, actor, ct).ConfigureAwait(false);
        return Results.Created($"{Program.Prefijo}/gerencial/obligaciones/{obligacionId}/pagos/{pago.Id}", pago);
    }

    private static async Task<IResult> ListarAsync(
        Guid obligacionId, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AuditoriaLecturaBackoffice auditoria, ServicioPagos pagos, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        if (usuario.EsSuperAdmin)
            await auditoria.RegistrarAsync(empresa, GerencialEndpoints.Recurso, ct).ConfigureAwait(false);
        return Results.Ok(await pagos.ListarAsync(empresa, obligacionId, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> AnularAsync(
        Guid pagoId, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, ServicioPagos pagos,
        INombreActor nombres, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        var actor = await nombres.NombreAsync(usuario, ct).ConfigureAwait(false);
        return Results.Ok(await pagos.AnularAsync(empresa, pagoId, actor, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> ImportarAsync(
        HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito, ServicioPagos pagos, INombreActor nombres,
        bool registrar, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeEscrituraAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, ct).ConfigureAwait(false);
        var archivo = await CargaEndpoints.ArchivoAsync(http.Request, ct).ConfigureAwait(false);
        var actor = registrar ? await nombres.NombreAsync(usuario, ct).ConfigureAwait(false) : null;
        return Results.Ok(await pagos.ImportarAsync(empresa, archivo, registrar, actor, ct).ConfigureAwait(false));
    }

    /// <summary>Plantilla con el encabezado <c>placa, vigencia, fecha, monto, referencia</c>.</summary>
    internal static byte[] Plantilla()
    {
        using var flujo = new MemoryStream();
        using (var libro = SpreadsheetDocument.Create(flujo, SpreadsheetDocumentType.Workbook))
        {
            var partes = libro.AddWorkbookPart();
            partes.Workbook = new Workbook();
            var hoja = partes.AddNewPart<WorksheetPart>();
            var fila = new Row { RowIndex = 1 };
            var columna = 'A';
            foreach (var nombre in ServicioPagos.Columnas)
            {
                fila.Append(new Cell { CellReference = $"{columna++}1", DataType = CellValues.InlineString, InlineString = new InlineString(new Text(nombre)) });
            }

            hoja.Worksheet = new Worksheet(new SheetData(fila));
            partes.Workbook.AppendChild(new Sheets(new Sheet { Id = partes.GetIdOfPart(hoja), SheetId = 1, Name = "Pagos" }));
        }

        return flujo.ToArray();
    }
}
