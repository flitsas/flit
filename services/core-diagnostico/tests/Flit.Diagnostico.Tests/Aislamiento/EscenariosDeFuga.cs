using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos.Carga;
using Flit.Diagnostico.Api.Modulos.Catalogos;
using Flit.Diagnostico.Api.Modulos.Comun;
using Flit.Diagnostico.Api.Modulos.Configuracion;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Dictamen;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Dictamen;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flit.Diagnostico.Tests.Aislamiento;

/// <summary>
/// Lo que una empresa sembró para un escenario: la URL a leer y los identificadores que su lectura devuelve. Lo que no debe
/// cruzar a la otra empresa son <see cref="Exclusivos"/> si se dan (un catálogo global devuelve lo mismo a todas: lo
/// exclusivo de la empresa es su id), o los mismos <see cref="Identificadores"/>.
/// </summary>
public sealed record Sembrado(string Url, IReadOnlyList<string> Identificadores, IReadOnlyList<string>? Exclusivos = null)
{
    public IReadOnlyList<string> QueNoCruzan => Exclusivos ?? Identificadores;
}

/// <summary>
/// Cómo sembrar datos de una empresa para un GET y qué identificadores no deben cruzar a la otra. <see cref="LeerTexto"/> (HU #13848)
/// lee el cuerpo de una respuesta binaria como texto (el texto extraído del PDF, las celdas del Excel); sin él, el cuerpo tal cual.
/// </summary>
public sealed record EscenarioDeFuga(
    string Ruta,
    Func<EmpresaDePrueba, CancellationToken, Task<Sembrado>> Sembrar,
    Func<HttpResponseMessage, CancellationToken, Task<string>>? LeerTexto = null)
{
    /// <summary>El cuerpo de <paramref name="respuesta"/> como texto, con <see cref="LeerTexto"/> si el escenario lo trae.</summary>
    public Task<string> TextoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(respuesta);
        return LeerTexto is { } leer ? leer(respuesta, ct) : respuesta.Content.ReadAsStringAsync(ct);
    }

    /// <summary>
    /// Forma corta: siembra una entidad de la empresa (su <c>TenantId</c> lo pone el guardado) y la URL es <see cref="Ruta"/>
    /// con <c>{id}</c> reemplazado por <paramref name="id"/> de esa entidad. Identificadores: ese id y el de la empresa.
    /// </summary>
    public static EscenarioDeFuga Con<T>(string ruta, Func<EmpresaDePrueba, T> crear, Func<T, Guid> id)
        where T : class, IEntidadDeEmpresa
    {
        ArgumentNullException.ThrowIfNull(crear);
        ArgumentNullException.ThrowIfNull(id);
        return new EscenarioDeFuga(ruta, async (empresa, ct) =>
        {
            var entidad = crear(empresa);
            await using var db = empresa.Db();
            db.Set<T>().Add(entidad);
            await db.SaveChangesAsync(ct);
            var propio = id(entidad).ToString();
            return new Sembrado(ruta.Replace("{id}", propio, StringComparison.Ordinal), [propio, empresa.Id.ToString()]);
        });
    }
}

/// <summary>
/// Punto de registro de la prueba de fuga (HU #13722). Cada GET del servicio fuera de <c>/health*</c> y <c>/backoffice/*</c>
/// suma aquí una línea en <see cref="Todos"/> con su patrón de ruta exacto (el de <c>RoutePattern.RawText</c>):
/// <code>
/// EscenarioDeFuga.Con(Program.Prefijo + "/diagnosticos/{id}", e => new Diagnostico { Nombre = "Lote" }, d => d.Id),
/// </code>
/// Sin esa línea, <c>Todo_endpoint_GET_tiene_escenario_de_fuga</c> falla y nombra el endpoint. Si la siembra no cabe en
/// una entidad, use el constructor con su propia función <see cref="EscenarioDeFuga.Sembrar"/>.
/// </summary>
public static class EscenariosDeFuga
{
    /// <summary>Sonda del arnés: un GET de prueba que lee por el contexto de datos, para que la suite nunca quede vacía.</summary>
    public const string RutaSonda = Program.Prefijo + "/__sonda-fuga/lecturas-backoffice";

    /// <summary>
    /// Sesión (HU #13724): no lee la base, todo sale del token. La URL de cada empresa lleva <c>?empresa=</c> con su id,
    /// así que con el token de A la URL de B pide la compañía B por parámetro y no debe devolver nada de ella.
    /// </summary>
    public const string RutaSesion = Program.Prefijo + "/sesion";

    /// <summary>
    /// Usuarios de Diagnóstico de la compañía (HU #14587, ADR-0089). La lista vive en core-api: el doble del gRPC
    /// (<see cref="Usuarios.UsuariosProductoFalso.PorEmpresa"/>) responde solo las filas de la empresa que core-diagnostico manda en
    /// <c>x-flit-tenant-id</c>. Con el token de A no aparece ningún usuario ni correo de B (SP-13). El patrón termina en <c>/</c> porque
    /// la ruta es la raíz del grupo.
    /// </summary>
    public const string RutaUsuarios = Program.Prefijo + "/usuarios/";

    /// <summary>
    /// Configuración de la compañía (HU #13741): cada empresa siembra su fila con un autor operativo propio, que la lectura
    /// devuelve junto con el id de la empresa; con el token de A no debe aparecer nada de B.
    /// </summary>
    public const string RutaConfiguracion = Program.Prefijo + ConfiguracionEndpoints.Ruta;

    /// <summary>
    /// Tipos de trámite (HU #13742): catálogo global de Trámites, igual para toda compañía. A debe recibir el catálogo y
    /// ninguna respuesta lleva el id de B (ni de ninguna compañía).
    /// </summary>
    public const string RutaTiposTramite = Program.Prefijo + TiposTramiteEndpoints.Ruta;

    /// <summary>
    /// Plantilla de carga masiva (HU #13749): un .xlsx fijo, igual para toda compañía. A debe recibir el libro (las rutas
    /// de sus partes van sin comprimir en el zip) y ninguna respuesta lleva el id de B (ni de ninguna compañía).
    /// </summary>
    public const string RutaPlantilla = Program.Prefijo + CargaEndpoints.RutaPlantilla;

    /// <summary>
    /// Grilla del tablero (HU #13743): cada empresa siembra un lote con un vehículo y su celda; la grilla devuelve el id del
    /// lote y el del vehículo, y con el token de A no debe aparecer nada de B (la de B responde 404).
    /// </summary>
    public const string RutaGrilla = Program.Prefijo + EndpointsTablero.RutaGrilla;

    /// <summary>Historial de estados del lote (HU #13743): devuelve el id del lote; el de B responde 404 al token de A.</summary>
    public const string RutaHistorial = Program.Prefijo + EndpointsTablero.RutaHistorial;

    /// <summary>
    /// Avance de celdas del lote (HU #14805): la respuesta no lleva ids, así que cada siembra deja un número de celdas distinto
    /// de la anterior y el marcador es su <c>"total":N,</c>; con el token de A el lote de B responde 404 sin ese total.
    /// </summary>
    public const string RutaAvance = Program.Prefijo + EndpointsTablero.RutaAvance;

    private static int _siembrasDeAvance;

    /// <summary>
    /// Detalle de una celda (HU #13798): cada empresa siembra un lote con la celda RUNT completada; el detalle devuelve el id
    /// de la celda y el del vehículo, y con el token de A la URL de B responde 404 sin nada de B.
    /// </summary>
    public const string RutaDetalleCelda = Program.Prefijo + EndpointsTablero.RutaDetalleCelda;

    /// <summary>
    /// Listado de diagnósticos de la compañía (HU #13845): cada empresa siembra un lote; el listado de A trae el id de su lote
    /// y nunca el de B (la URL es la misma para las dos: la compañía sale del token).
    /// </summary>
    public const string RutaListado = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Diagnosticos.DiagnosticosEndpoints.Ruta;

    /// <summary>
    /// PDF corporativo de un vehículo (HU #13848): cada empresa siembra un lote con un vehículo terminado; el texto extraído del PDF
    /// (<see cref="Reportes.PdfDePrueba.TextoAsync"/>) trae el ID del diagnóstico, y con el token de A el PDF de B responde 404 sin
    /// nada de B.
    /// </summary>
    public const string RutaPdfVehiculo = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Reportes.ReportesEndpoints.RutaPdfVehiculo;

    /// <summary>
    /// Excel del lote (HU #13849): cada empresa siembra un lote con un vehículo terminado; las celdas del .xlsx
    /// (<see cref="Reportes.ExcelDePrueba.TextoAsync"/>, lector OpenXml) traen el ID del diagnóstico en la hoja «Diagnóstico», y con
    /// el token de A el Excel de B responde 404 sin nada de B.
    /// </summary>
    public const string RutaExcelLote = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Reportes.ReportesEndpoints.RutaExcelLote;

    /// <summary>
    /// Preferencia de columnas del Excel (HU #14812, ADR-0096): cada empresa siembra la del usuario de su token con un
    /// <c>actualizada_en</c> propio; con el token de A no aparece el instante de B (la URL es la misma: usuario y empresa salen del token).
    /// </summary>
    public const string RutaPreferenciaColumnas = Program.Prefijo + "/preferencias/excel-columnas";

    /// <summary>
    /// Estado del ZIP del lote (HU #13850): cada empresa siembra un lote con un vehículo terminado y pide su ZIP; el estado devuelve
    /// el id de la evidencia, y con el token de A el estado del ZIP de B responde 404 sin nada de B.
    /// </summary>
    public const string RutaEstadoEvidencia = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Reportes.EvidenciasEndpoints.RutaEstadoEvidencia;

    /// <summary>
    /// Archivo del ZIP del lote (HU #13850): cada empresa siembra un lote con un vehículo terminado, pide su ZIP y la cola lo
    /// genera (la cola es de todas las compañías); el contenido leído (<see cref="Reportes.ZipDePrueba.TextoAsync"/>: nombres de
    /// las entradas, índice y texto de cada PDF) trae el ID del diagnóstico, la placa y la clase del vehículo (solo en el PDF), y con
    /// el token de A el ZIP de B responde 404 sin el id del lote de B.
    /// </summary>
    public const string RutaArchivoEvidencia = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Reportes.EvidenciasEndpoints.RutaArchivoEvidencia;

    /// <summary>
    /// Dictamen vigente de un vehículo (corte 7): cada empresa siembra un dictamen real cuyo alertamiento lleva un texto exclusivo
    /// de esa empresa. El DTO no trae ids, así que lo que A debe leer y lo que no debe cruzar es ese texto; con el token de A la URL
    /// de B no devuelve el dictamen de B.
    /// </summary>
    public const string RutaDictamen = Program.Prefijo + DictamenEndpoints.Ruta;

    /// <summary>
    /// Operaciones «Crear trámite» del lote (Punto 4, incremento 3; ADR-0072 (d)8): cada empresa siembra un lote con un vehículo, una
    /// operación MASIVA y su ítem; el listado devuelve el id de la operación, y con el token de A el de B responde 404 sin el id de la
    /// operación ni el del vehículo de B.
    /// </summary>
    public const string RutaOperacionesDerivacion = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Derivacion.DerivacionEndpoints.RutaOperaciones;

    /// <summary>
    /// Detalle de una operación «Crear trámite» (Punto 4, incremento 3): devuelve el id de la operación y el vehículo de su ítem; con
    /// el token de A el de B responde 404 sin nada de B.
    /// </summary>
    public const string RutaOperacionDerivacion = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Derivacion.DerivacionEndpoints.RutaOperacion;

    /// <summary>
    /// Bandeja de la campana (HU #14563 B8, AC38): cada empresa siembra un lote y una notificación para el usuario de su token; la
    /// bandeja devuelve el id del lote, y con el token de A no aparece nada del lote de B.
    /// </summary>
    public const string RutaNotificaciones = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Notificaciones.NotificacionesEndpoints.Ruta;

    /// <summary>
    /// Detalle del saneamiento para el cliente (HU #14576 AC26, AC33): cada empresa siembra un lote con un vehículo y su saneamiento;
    /// el detalle devuelve el id del saneamiento, y con el token de A el de B responde 404 sin nada de B.
    /// </summary>
    public const string RutaSaneamiento = Program.Prefijo + DiagnosticosEndpoints.Ruta + "/{id:guid}/vehiculos/{vid:guid}/saneamiento";

    /// <summary>
    /// Evidencia de un renglón para el cliente (HU #14576 AC47): cada empresa siembra un saneamiento con un renglón cuya evidencia es un
    /// PDF con un texto exclusivo de la empresa; con el token de A la evidencia de B responde 404 sin ese texto.
    /// </summary>
    public const string RutaEvidenciaSaneamiento = RutaSaneamiento + "/renglones/{rid:guid}/evidencia";

    /// <summary>
    /// Feature B (oleada 5) — PDF del saneamiento de la compañía: cada empresa siembra un vehículo terminado con su placa exclusiva y su
    /// saneamiento; el PDF propio trae esa placa y el de la otra empresa (404 H-2) no.
    /// </summary>
    public const string RutaSaneamientoPdf = RutaSaneamiento + "/historial/pdf";

    /// <summary>
    /// Feature B (oleada 5) — PDF de la auditoría de consulta de la compañía: cada empresa siembra una celda de su vehículo con placa
    /// exclusiva; el PDF propio trae esa placa y el de la otra empresa (404 H-2) no.
    /// </summary>
    public const string RutaAuditoriaConsultaPdf = RutaDetalleCelda + "/auditoria/pdf";

    /// <summary>
    /// Panel de deuda (HU #14576 AC36, BE-C): cada empresa siembra un vehículo terminado; el panel devuelve su id y con el token de A el
    /// de B responde 404 sin él. El PDF y el Excel del panel siguen el mismo patrón: el PDF lleva la placa exclusiva de la empresa; el
    /// Excel de un vehículo no lleva placa, así que lo que no cruza es el id de la empresa (como la plantilla).
    /// </summary>
    public const string RutaDeuda = Program.Prefijo + DiagnosticosEndpoints.Ruta + "/{id:guid}/vehiculos/{vid:guid}/deuda";

    /// <summary>
    /// Consultas de impuesto del vehículo (HU #14959, B9): cada empresa siembra la celda del impuesto con un intento; la lista devuelve
    /// el id del intento y con el token de A la del vehículo de B responde 404 sin él.
    /// </summary>
    public const string RutaConsultasImpuesto = Program.Prefijo + DiagnosticosEndpoints.Ruta + "/{id:guid}/vehiculos/{vid:guid}/impuesto/consultas";

    /// <summary>
    /// Contactos de liquidación del impuesto (HU #14959, D8): viven en core-impuestos y el BFF los lee por gRPC con la compañía del
    /// token. Cada empresa siembra su contacto en el doble <see cref="Configuracion.ImpuestosContactosFalso"/> (que responde por la
    /// empresa de la metadata); con el token de A no aparece el de B.
    /// </summary>
    public const string RutaContactosImpuesto = Program.Prefijo + "/configuracion/contactos-impuesto";

    public const string RutaCoberturaContactosImpuesto = RutaContactosImpuesto + "/cobertura";

    public const string RutaDeudaPdf = RutaDeuda + "/pdf";

    public const string RutaDeudaExcel = RutaDeuda + "/excel";

    /// <summary>
    /// Descarga de la liquidación del impuesto por vigencia (D5): cada empresa siembra la celda del impuesto COMPLETADO con un
    /// <c>liquidacion_id</c> exclusivo; el doble <see cref="ClienteConsultasDeFuga"/> lo devuelve dentro del PDF. Con el token de A
    /// la liquidación de B responde 404 sin ese identificador (el lote de otra empresa no es visible y no se llama a la fuente).
    /// </summary>
    public const string RutaLiquidacionImpuesto = Program.Prefijo + global::Flit.Diagnostico.Api.Modulos.Reportes.ReportesEndpoints.RutaLiquidacionImpuesto;

    /// <summary>Grilla de placas (HU #14576 AC39, BE-C): devuelve el id del vehículo de la empresa y nada de la otra.</summary>
    public const string RutaVehiculos = Program.Prefijo + "/vehiculos";

    /// <summary>
    /// Estadísticas de la compañía (HU #14579, BE-1, E1): solo conteos; el ámbito lleva el id de la empresa del token y nunca el de
    /// la otra (la URL es la misma para las dos: la compañía sale del token).
    /// </summary>
    public const string RutaEstadisticas = Estadisticas.EstadisticasDePrueba.RutaCompania;

    /// <summary>Catálogo de reportes de la compañía (HU #14579, BE-2): no lee datos de ninguna compañía.</summary>
    public const string RutaCatalogoReportes = Program.Prefijo + "/reportes";

    /// <summary>Reporte en pantalla de la compañía (HU #14579, BE-2): placa y documento completo de la propia, nada de la otra.</summary>
    public const string RutaReporte = RutaCatalogoReportes + "/{tipo}";

    public static IReadOnlyList<EscenarioDeFuga> Todos { get; } =
    [
        new EscenarioDeFuga(RutaCatalogoReportes, (empresa, _) =>
            Task.FromResult(new Sembrado(RutaCatalogoReportes, ["vehiculos"], Exclusivos: [empresa.Id.ToString()]))),
        new EscenarioDeFuga(RutaReporte, async (empresa, ct) =>
        {
            var (placa, documento) = DePrueba(empresa);
            await Reportes.Catalogo.ReportesDePrueba.LoteAsync(empresa, [new(placa, Propietarios: [new("CC", documento)])], ct);
            return new Sembrado(Reportes.Catalogo.ReportesDePrueba.Ruta("vehiculos"), [placa, documento], Exclusivos: [documento]);
        }),
        new EscenarioDeFuga(RutaReporte + "/excel", async (empresa, ct) =>
        {
            var (placa, documento) = DePrueba(empresa);
            await Reportes.Catalogo.ReportesDePrueba.LoteAsync(empresa, [new(placa, Propietarios: [new("CC", documento)])], ct);
            return new Sembrado(Reportes.Catalogo.ReportesDePrueba.Ruta("vehiculos", sufijo: "/excel"), [placa, documento], Exclusivos: [documento]);
        }, Reportes.ExcelDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaReporte + "/pdf", async (empresa, ct) =>
        {
            var (placa, documento) = DePrueba(empresa);
            await Reportes.Catalogo.ReportesDePrueba.LoteAsync(empresa, [new(placa, Propietarios: [new("CC", documento)])], ct);
            return new Sembrado(Reportes.Catalogo.ReportesDePrueba.Ruta("vehiculos", sufijo: "/pdf"), [placa, documento], Exclusivos: [documento]);
        }, Reportes.PdfDePrueba.TextoAsync),
        EscenarioDeFuga.Con(RutaSonda, _ => new LecturaBackoffice { EmpresaConsultada = Guid.NewGuid(), UsuarioId = Guid.NewGuid(), Ruta = "/sonda" }, l => l.Id),
        new EscenarioDeFuga(RutaSesion, (empresa, _) =>
            Task.FromResult(new Sembrado($"{RutaSesion}?empresa={empresa.Id}", [empresa.Id.ToString()]))),
        new EscenarioDeFuga(RutaUsuarios, (empresa, _) =>
        {
            var plataforma = (Usuarios.UsuariosProductoFalso)empresa.Api.App.Services
                .GetRequiredService<Flit.Platform.Grpc.V1.UsuariosProductoService.UsuariosProductoServiceClient>();
            var usuario = Guid.NewGuid();
            var fila = Usuarios.UsuariosDePrueba.Fila(usuario);
            fila.Email = $"fuga.{empresa.Id:N}@empresa.test";
            plataforma.PorEmpresa[empresa.Id.ToString()] = [fila];
            return Task.FromResult(new Sembrado(Program.Prefijo + "/usuarios", [usuario.ToString(), fila.Email]));
        }),
        EscenarioDeFuga.Con(RutaConfiguracion, _ => new ConfiguracionEmpresa { OperativaActualizadaPor = Guid.NewGuid() }, c => c.OperativaActualizadaPor!.Value),
        new EscenarioDeFuga(RutaTiposTramite, (empresa, _) =>
            Task.FromResult(new Sembrado(RutaTiposTramite, ["TRASPASO_STANDARD"], Exclusivos: [empresa.Id.ToString()]))),
        new EscenarioDeFuga(RutaPlantilla, (empresa, _) =>
            Task.FromResult(new Sembrado(RutaPlantilla, ["[Content_Types].xml", "xl/worksheets/sheet1.xml"], Exclusivos: [empresa.Id.ToString()]))),
        new EscenarioDeFuga(RutaGrilla, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST901", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            return new Sembrado(Tablero.Tablero.RutaGrilla(lote.Id), [lote.Id.ToString(), lote.Vehiculos.Single().Id.ToString()]);
        }),
        new EscenarioDeFuga(RutaHistorial, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST902", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            return new Sembrado(Tablero.Tablero.RutaHistorial(lote.Id), [lote.Id.ToString()]);
        }),
        new EscenarioDeFuga(RutaAvance, async (empresa, ct) =>
        {
            var celdas = 1 + (Interlocked.Increment(ref _siembrasDeAvance) % 5);
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos:
                [.. Enumerable.Range(1, celdas).Select(i => new Tablero.VehiculoSembrado($"TST{950 + i}", [new(Fuente.Runt, EstadoCelda.Completado, 1)]))]);
            return new Sembrado(Tablero.Tablero.RutaAvance(lote.Id), [$"\"total\":{celdas},"]);
        }),
        new EscenarioDeFuga(RutaDetalleCelda, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST903", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            var celda = await Tablero.Tablero.PayloadAsync(empresa, lote.Celdas.Single(),
                """{"placa":"TST903","clase":"AUTOMOVIL","propietarios":[],"locatarios":0}""", ct);
            return new Sembrado(Tablero.Tablero.RutaDetalle(lote.Id, celda.VehiculoId, "RUNT"), [celda.Id.ToString(), celda.VehiculoId.ToString()]);
        }),
        new EscenarioDeFuga(RutaEstadisticas, async (empresa, ct) =>
        {
            await Estadisticas.EstadisticasDePrueba.LoteAsync(empresa, Estadisticas.EstadisticasDePrueba.Dia(0), ct, placas: ["TST9E1"]);
            var hoy = Estadisticas.EstadisticasDePrueba.Hoy;
            return new Sembrado(Estadisticas.EstadisticasDePrueba.Ruta(hoy, hoy), [empresa.Id.ToString()]);
        }),
        new EscenarioDeFuga(RutaListado, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote del listado", vehiculos: [new("TST904", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            return new Sembrado(RutaListado, [lote.Id.ToString()]);
        }),
        new EscenarioDeFuga(RutaPdfVehiculo, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote del PDF", vehiculos: [new("TST905", [new(Fuente.Runt, EstadoCelda.Pendiente, 1)])]);
            await Tablero.Tablero.PayloadAsync(empresa, lote.Celdas.Single(),
                """{"placa":"TST905","clase":"AUTOMOVIL","propietarios":[],"locatarios":0}""", ct);
            return new Sembrado(Reportes.PdfDePrueba.Ruta(lote.Id, lote.Vehiculos.Single().Id), [lote.Id.ToString()]);
        }, Reportes.PdfDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaExcelLote, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote del Excel", vehiculos: [new("TST906", [new(Fuente.Runt, EstadoCelda.Pendiente, 1)])]);
            var celda = await Tablero.Tablero.PayloadAsync(empresa, lote.Celdas.Single(),
                """{"placa":"TST906","clase":"AUTOMOVIL","propietarios":[],"locatarios":0}""", ct);
            // HU #14752 SP-9: el Excel v4 lleva en claro el documento y el nombre del locatario; los de cada empresa son exclusivos.
            var (_, documento) = DePrueba(empresa);
            var nombre = $"LOCATARIO FUGA {documento}";
            await Reportes.ExcelLoteTests.SembrarLocatarioEnClaroAsync(empresa, celda, documento, nombre, ct);
            return new Sembrado(Reportes.ExcelDePrueba.Ruta(lote.Id), [lote.Id.ToString(), documento, nombre], Exclusivos: [lote.Id.ToString(), documento, nombre]);
        }, Reportes.ExcelDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaPreferenciaColumnas, async (empresa, ct) =>
        {
            var n = Math.Abs(empresa.Id.GetHashCode());
            var actualizada = new DateTimeOffset(2025, 1 + (n % 12), 1 + (n % 28), n % 24, (n / 24) % 60, (n / 1440) % 60, TimeSpan.Zero);
            await Preferencias.Hu14812PreferenciaColumnasTests.SembrarAsync(empresa, Tablero.Tablero.Usuario(empresa.Token), actualizada, ct, "placa");
            var marca = actualizada.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            return new Sembrado(RutaPreferenciaColumnas, [marca, "\"guardada\":true"], Exclusivos: [marca]);
        }),
        new EscenarioDeFuga(RutaEstadoEvidencia, async (empresa, ct) =>
        {
            var (lote, evidencia) = await ZipSembradoAsync(empresa, "TST907", procesar: false, ct);
            return new Sembrado(Reportes.ZipDePrueba.RutaEstado(lote, evidencia), [evidencia.ToString()]);
        }),
        new EscenarioDeFuga(RutaArchivoEvidencia, async (empresa, ct) =>
        {
            var (lote, evidencia) = await ZipSembradoAsync(empresa, "TST908", procesar: true, ct);
            // AUTOMOVIL solo sale en el texto del PDF (no en el índice ni en los nombres): prueba que se leyó el PDF. Las dos
            // compañías siembran la misma placa ficticia, así que lo que no debe cruzar es el id del lote.
            return new Sembrado(Reportes.ZipDePrueba.RutaArchivo(lote, evidencia), [lote.ToString(), "TST908", "AUTOMOVIL"], Exclusivos: [lote.ToString()]);
        }, Reportes.ZipDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaDictamen, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST909", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            var vehiculo = lote.Vehiculos.Single().Id;
            var exclusivo = $"ALERTA-DE-{empresa.Id}";
            await using var db = empresa.Db();
            db.Add(new DictamenVehiculo
            {
                VehiculoId = vehiculo,
                Version = 1,
                Vigente = true,
                Veredicto = "VIABLE",
                Alertamientos = $$"""[{"codigo":"SOAT_NO_VIGENTE","texto":"{{exclusivo}}","efecto":"BLOQUEA","fuente":"RUNT"}]""",
                CatalogoVersion = CatalogoReglasDictamen.Version,
                RedactadoPor = "PLANTILLA",
                EstadoRedaccion = "PENDIENTE",
                CreadoEn = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            return new Sembrado($"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote.Id}/vehiculos/{vehiculo}/dictamen", [exclusivo]);
        }),
        new EscenarioDeFuga(RutaNotificaciones, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST912", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            var usuario = Guid.Parse(new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(empresa.Token).Subject);
            await using var db = empresa.Db();
            db.Add(new global::Flit.Diagnostico.Api.Modulos.Notificaciones.Notificacion
            {
                TenantId = empresa.Id,
                UsuarioId = usuario,
                Tipo = global::Flit.Diagnostico.Api.Modulos.Notificaciones.Notificacion.LoteTerminado,
                DiagnosticoId = lote.Id,
                ReferenciaId = Guid.NewGuid(),
                CreadaEn = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            return new Sembrado(RutaNotificaciones, [lote.Id.ToString()]);
        }),
        new EscenarioDeFuga(RutaSaneamiento, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST913", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            var vehiculo = lote.Vehiculos.Single().Id;
            var saneamiento = await Saneamiento.SaneamientoDePrueba.SembrarAsync(empresa, lote.Id, vehiculo, global::Flit.Diagnostico.Domain.Saneamiento.EstadoSaneamiento.Solicitado, ct);
            // HU #14810: con su reconsulta terminada; el instante del cierre es exclusivo de la empresa y no debe cruzar.
            var cierre = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(Random.Shared.Next(1, 2_000_000));
            var reconsulta = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["v"] = 1,
                ["iniciada_en"] = cierre.AddMinutes(-2),
                ["vence_en"] = cierre.AddMinutes(13),
                ["consultas"] = new Dictionary<string, object?>
                {
                    ["SIMIT_VEHICULO"] = new Dictionary<string, object?>
                    {
                        ["fuentes"] = new Dictionary<string, string> { ["SIMIT_VEHICULO"] = "NO_SANEADO" },
                        ["motivo"] = null,
                        ["intentos_auto"] = 0,
                        ["trabajo_id"] = null,
                        ["disponible_desde"] = null,
                        ["lanzada_en"] = cierre.AddMinutes(-2),
                        ["terminada_en"] = cierre,
                        ["payload_parcial"] = null,
                    },
                },
            });
            await using (var db = empresa.Db())
                await db.Set<global::Flit.Diagnostico.Api.Modulos.Saneamiento.Saneamiento>().Where(s => s.Id == saneamiento.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Reconsulta, reconsulta), ct);
            return new Sembrado(Saneamiento.SaneamientoDePrueba.Ruta(lote.Id, vehiculo), [saneamiento.Id.ToString(), $"{cierre:yyyy-MM-ddTHH:mm:ss}"]);
        }),
        new EscenarioDeFuga(RutaEvidenciaSaneamiento, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST914", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
            var vehiculo = lote.Vehiculos.Single().Id;
            var saneamiento = await Saneamiento.SaneamientoDePrueba.SembrarAsync(empresa, lote.Id, vehiculo, global::Flit.Diagnostico.Domain.Saneamiento.EstadoSaneamiento.EnGestion, ct);
            var exclusivo = $"EVID-{empresa.Id:N}";
            await using var db = empresa.Db();
            var archivo = new global::Flit.Diagnostico.Api.Infraestructura.Archivos.ArchivoLocal
            {
                Tipo = "PDF", Nombre = "evidencia.pdf", ContentType = "application/pdf",
                Contenido = System.Text.Encoding.ASCII.GetBytes($"%PDF-1.7\n{exclusivo}\n%%EOF\n"), CreadoEn = DateTimeOffset.UtcNow,
            };
            db.Add(archivo);
            var renglon = new global::Flit.Diagnostico.Api.Modulos.Saneamiento.RenglonSaneamiento
            {
                SaneamientoId = saneamiento.Id, Fuente = global::Flit.Diagnostico.Domain.Saneamiento.FuenteSaneamiento.Impuesto,
                Hallazgo = global::Flit.Diagnostico.Domain.Saneamiento.HallazgoSaneamiento.Deuda, Automatico = true, CreadoPor = Guid.NewGuid(),
                CreadoEn = DateTimeOffset.UtcNow, EvidenciaReferencia = $"db:{archivo.Id:D}", EvidenciaNombre = "pago.pdf",
                EvidenciaSha256 = new string('a', 64), EvidenciaTamano = 10, EvidenciaSubidaPor = Guid.NewGuid(), EvidenciaSubidaEn = DateTimeOffset.UtcNow,
            };
            db.Add(renglon);
            await db.SaveChangesAsync(ct);
            return new Sembrado($"{Saneamiento.SaneamientoDePrueba.Ruta(lote.Id, vehiculo)}/renglones/{renglon.Id}/evidencia", [exclusivo]);
        }),
        new EscenarioDeFuga(RutaSaneamientoPdf, async (empresa, ct) =>
        {
            var (lote, vehiculo) = await TerminadoAsync(empresa, ct);
            await Saneamiento.SaneamientoDePrueba.SembrarAsync(empresa, lote, vehiculo, global::Flit.Diagnostico.Domain.Saneamiento.EstadoSaneamiento.Solicitado, ct);
            return new Sembrado($"{Saneamiento.SaneamientoDePrueba.Ruta(lote, vehiculo)}/historial/pdf", [PlacaDe(empresa)]);
        }, Reportes.PdfDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaAuditoriaConsultaPdf, async (empresa, ct) =>
        {
            var (lote, vehiculo) = await TerminadoAsync(empresa, ct);
            return new Sembrado($"{Tablero.Tablero.RutaDetalle(lote, vehiculo, "RUNT")}/auditoria/pdf", [PlacaDe(empresa)]);
        }, Reportes.PdfDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaContactosImpuesto, (empresa, _) => Task.FromResult(SembrarContactoImpuesto(empresa, RutaContactosImpuesto))),
        new EscenarioDeFuga(RutaCoberturaContactosImpuesto, (empresa, _) => Task.FromResult(SembrarContactoImpuesto(empresa, RutaCoberturaContactosImpuesto))),
        new EscenarioDeFuga(RutaConsultasImpuesto, async (empresa, ct) =>
        {
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote de impuesto", vehiculos:
                [new(PlacaDe(empresa), [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Completado, 1)])]);
            var celda = lote.Celdas.Single(c => c.Fuente == Fuente.ImpuestoDepartamental);
            var intento = new IntentoConsulta
            {
                DiagnosticoId = celda.DiagnosticoId,
                VehiculoId = celda.VehiculoId,
                ConsultaId = celda.Id,
                Fuente = celda.Fuente,
                Disparador = DisparadorIntento.Auto,
                Inicio = DateTimeOffset.UtcNow,
                Fin = DateTimeOffset.UtcNow,
                Estado = ResultadoIntento.Success,
            };
            await using (var db = empresa.Db())
            {
                db.Add(intento);
                await db.SaveChangesAsync(ct);
            }

            return new Sembrado($"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote.Id}/vehiculos/{celda.VehiculoId}/impuesto/consultas", [intento.Id.ToString()]);
        }),
        new EscenarioDeFuga(RutaDeuda, async (empresa, ct) =>
        {
            var (lote, vehiculo) = await TerminadoAsync(empresa, ct);
            return new Sembrado(Saneamiento.DeudaDePrueba.RutaPanel(lote, vehiculo), [vehiculo.ToString()]);
        }),
        new EscenarioDeFuga(RutaDeudaPdf, async (empresa, ct) =>
        {
            var (lote, vehiculo) = await TerminadoAsync(empresa, ct);
            return new Sembrado(Saneamiento.DeudaDePrueba.RutaPdf(lote, vehiculo), [PlacaDe(empresa)]);
        }, Reportes.PdfDePrueba.TextoAsync),
        new EscenarioDeFuga(RutaDeudaExcel, async (empresa, ct) =>
        {
            var (lote, vehiculo) = await TerminadoAsync(empresa, ct);
            return new Sembrado(Saneamiento.DeudaDePrueba.RutaExcel(lote, vehiculo), ["xl/worksheets/sheet1.xml"], Exclusivos: [empresa.Id.ToString(), vehiculo.ToString()]);
        }),
        new EscenarioDeFuga(RutaLiquidacionImpuesto, async (empresa, ct) =>
        {
            var placa = PlacaDe(empresa);
            var archivo = $"liq-{empresa.Id:N}";
            var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote del impuesto", alcance: [Fuente.Runt, Fuente.ImpuestoDepartamental],
                vehiculos: [new(placa, [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
            await Tablero.Tablero.PayloadAsync(empresa, lote.Celda(placa, Fuente.ImpuestoDepartamental),
                $$"""{"monto_total":1000,"tiene_deuda":true,"vigencias":[{"anio":2025,"valor":1000,"pagada":false,"liquidacion_id":"{{archivo}}"}]}""", ct);
            var vehiculo = lote.Vehiculos.Single().Id;
            return new Sembrado($"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote.Id}/vehiculos/{vehiculo}/impuesto/liquidaciones/2025", [archivo]);
        }),
        new EscenarioDeFuga(RutaVehiculos, async (empresa, ct) =>
        {
            var (_, vehiculo) = await TerminadoAsync(empresa, ct);
            return new Sembrado(RutaVehiculos, [vehiculo.ToString()]);
        }),
        new EscenarioDeFuga(RutaOperacionesDerivacion, async (empresa, ct) =>
        {
            var (lote, operacion, vehiculo) = await OperacionSembradaAsync(empresa, "TST910", ct);
            return new Sembrado($"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote}/tramites/operaciones", [operacion.ToString()],
                Exclusivos: [operacion.ToString(), vehiculo.ToString()]);
        }),
        new EscenarioDeFuga(RutaOperacionDerivacion, async (empresa, ct) =>
        {
            var (lote, operacion, vehiculo) = await OperacionSembradaAsync(empresa, "TST911", ct);
            return new Sembrado($"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote}/tramites/operaciones/{operacion}", [operacion.ToString(), vehiculo.ToString()]);
        }),
    ];

    /// <summary>Placa ficticia exclusiva de la empresa (para los escenarios cuyo cuerpo no trae ids).</summary>
    private static string PlacaDe(EmpresaDePrueba empresa) => "D" + empresa.Id.ToString("N")[..5].ToUpperInvariant();

    /// <summary>Lote con un vehículo terminado (RUNT y SIMIT del vehículo completados) con la placa exclusiva de la empresa.</summary>
    private static async Task<(Guid Lote, Guid Vehiculo)> TerminadoAsync(EmpresaDePrueba empresa, CancellationToken ct)
    {
        var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote de deuda", vehiculos:
            [new(PlacaDe(empresa), [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitVehiculo, EstadoCelda.Completado, 1)])]);
        return (lote.Id, lote.Vehiculos.Single().Id);
    }

    /// <summary>Lote con un vehículo y una operación MASIVA con su ítem PENDIENTE, sembrados por el contexto de la empresa.</summary>
    private static async Task<(Guid Lote, Guid Operacion, Guid Vehiculo)> OperacionSembradaAsync(EmpresaDePrueba empresa, string placa, CancellationToken ct)
    {
        var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos: [new(placa, [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
        var vehiculo = lote.Vehiculos.Single().Id;
        var ahora = DateTimeOffset.UtcNow;
        await using var db = empresa.Db();
        var operacion = global::Flit.Diagnostico.Api.Modulos.Derivacion.OperacionDerivacion.Masiva(empresa.Id, lote.Id, "TRASPASO_STANDARD", Guid.NewGuid(), 1, ahora);
        db.Add(operacion);
        db.Add(global::Flit.Diagnostico.Api.Modulos.Derivacion.ItemDerivacion.Pendiente(operacion, vehiculo, 1, ahora));
        await db.SaveChangesAsync(ct);
        return (lote.Id, operacion.Id, vehiculo);
    }

    /// <summary>Lote con un vehículo terminado y su ZIP pedido (y generado por la cola si <paramref name="procesar"/>).</summary>
    private static async Task<(Guid Lote, Guid Evidencia)> ZipSembradoAsync(EmpresaDePrueba empresa, string placa, bool procesar, CancellationToken ct)
    {
        var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, nombre: "Lote del ZIP", vehiculos: [new(placa, [new(Fuente.Runt, EstadoCelda.Pendiente, 1)])]);
        await Tablero.Tablero.PayloadAsync(empresa, lote.Celdas.Single(), $$"""{"placa":"{{placa}}","clase":"AUTOMOVIL","propietarios":[],"locatarios":0}""", ct);
        var (respuesta, pedido) = await Reportes.ZipDePrueba.PedirAsync(empresa.Cliente(), lote.Id, ct);
        if (respuesta.StatusCode != System.Net.HttpStatusCode.Accepted)
            throw new InvalidOperationException($"El pedido del ZIP respondió {(int)respuesta.StatusCode}: {pedido}");
        if (procesar)
            await Reportes.ZipDePrueba.DrenarAsync(empresa.Api, ct);
        return (lote.Id, pedido.GetProperty("id").GetGuid());
    }

    /// <summary>Placa y documento ficticios distintos por compañía (derivados de su id).</summary>
    private static (string Placa, string Documento) DePrueba(EmpresaDePrueba empresa)
    {
        var n = Math.Abs(empresa.Id.GetHashCode()) % 1000;
        return ($"FUG{n:D3}", $"55{Math.Abs(empresa.Id.GetHashCode()):D8}"[..10]);
    }

    public static EscenarioDeFuga Buscar(string ruta) => Todos.Single(e => e.Ruta == ruta);

    /// <summary>Un contacto propio de Antioquia con el id de la empresa en el nombre, en el doble de core-impuestos.</summary>
    private static Sembrado SembrarContactoImpuesto(EmpresaDePrueba empresa, string url)
    {
        var impuestos = (Configuracion.ImpuestosContactosFalso)empresa.Api.App.Services
            .GetRequiredService<Flit.Impuestos.Grpc.V1.ImpuestosService.ImpuestosServiceClient>();
        var contacto = Configuracion.ImpuestosContactosFalso.Contacto($"Sede {empresa.Id:N}", departamentos: ["05"], correo: $"fuga.{empresa.Id:N}@empresa.test");
        impuestos.PorEmpresa[empresa.Id.ToString()] = [contacto];
        return new Sembrado(url, [contacto.Id, contacto.Nombre]);
    }

    /// <summary>Mapea las sondas del arnés en la API de prueba (no existen en el servicio real).</summary>
    public static void MapearSondas(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(RutaSonda, async (DiagnosticoDb db, CancellationToken ct) =>
                Results.Ok(await db.Set<LecturaBackoffice>().AsNoTracking()
                    .OrderBy(l => l.Fecha).Take(100)
                    .Select(l => new { l.Id, l.TenantId, l.EmpresaConsultada })
                    .ToListAsync(ct)))
            .RequireAuthorization();
    }

    /// <summary>Patrones de los GET registrados que deben tener escenario y no lo tienen.</summary>
    public static IReadOnlyList<string> EndpointsSinEscenario(IEnumerable<EndpointDataSource> fuentes)
    {
        ArgumentNullException.ThrowIfNull(fuentes);
        var conEscenario = Todos.Select(e => e.Ruta).ToHashSet(StringComparer.Ordinal);
        return fuentes.SelectMany(f => f.Endpoints).OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(HttpMethods.Get) == true)
            .Select(e => "/" + (e.RoutePattern.RawText ?? string.Empty).TrimStart('/'))
            .Where(r => !Exento(r) && !conEscenario.Contains(r))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    private static bool Exento(string ruta) =>
        ruta == "/health" || ruta.StartsWith("/health/", StringComparison.Ordinal)
        || ruta.StartsWith(Program.Prefijo + "/backoffice/", StringComparison.Ordinal);
}
