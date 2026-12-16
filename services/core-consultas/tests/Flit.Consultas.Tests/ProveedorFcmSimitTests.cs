using Flit.Consultas.Api.Comparendos;
using Flit.Consultas.Grpc.V1;
using FluentAssertions;
using Xunit;

namespace Flit.Consultas.Tests;

public sealed class ProveedorFcmSimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Fcm_Placa_MapeaCamposSinInventarFotodeteccionNiPago()
    {
        var conexion = new ConexionFcmDePrueba(Fixture("placa-con-datos"));
        var proveedor = new ProveedorFcmSimit(conexion, habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(PorPlaca(), Ct);

        conexion.Solicitudes.Should().Equal(new SolicitudEstadoCuentaFcm(CanalComparendos.SimitPlaca, "ABC123"));
        var parcial = respuesta.Parciales.Should().ContainSingle().Subject;
        parcial.Resultado.Should().Be(ResultadoFuente.ExitosaConDatos);
        var c = parcial.Comparendos.Should().ContainSingle().Subject;
        (c.Numero, c.Placa, c.Secretaria, c.CodigoInfraccion, c.DescripcionInfraccion)
            .Should().Be(("11001000000041234567", "ABC123", "BOGOTA D.C.", "C29", "Velocidad"));
        (c.FechaImposicion, c.FechaNotificacion, c.FechaResolucion, c.FechaCoactivo)
            .Should().Be(("2026-09-28", "2026-10-02", "2026-10-05", "2026-10-06"));
        (c.ValorCapital, c.ValorTotal, c.EstadoFuente, c.EstadoCartera, c.EstadoCarteraCodigo)
            .Should().Be(("580000.00", "604100.00", "Pendiente de pago", "Cobro coactivo", "12"));
        (c.NumeroResolucion, c.NumeroCoactivo, c.EstadoPago, c.ReferenciaPago, c.LiquidacionImpresa, c.PoseeCurso)
            .Should().Be(("R-PRUEBA", "C-PRUEBA", "En proceso", "P-PRUEBA", true, true));
        (c.HasEsFotomulta, c.HasHoraImposicion, c.HasNumeroDocumentoInfractor, c.HasListaOrigen, c.HasValorIntereses, respuesta.HasRespuestaCruda)
            .Should().Be((false, false, false, false, false, false));
    }

    [Fact]
    public async Task Fcm_PlacaVacia_PazSalvoFalsoEsExitoVacio()
    {
        var proveedor = new ProveedorFcmSimit(new ConexionFcmDePrueba(Fixture("placa-vacia")), habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(PorPlaca(), Ct);
        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.ExitosaVacia && p.Comparendos.Count == 0);
    }

    [Theory]
    [InlineData("900123456", "900123456")]
    [InlineData("9001234568", "9001234568")]
    [InlineData("900123456-8", "9001234568")]
    public async Task Fcm_Nit_ConservaLaVarianteSinAgregarOtroDv(string nit, string documento)
    {
        var conexion = new ConexionFcmDePrueba(Fixture("nit-con-datos"));
        var proveedor = new ProveedorFcmSimit(conexion, habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(new() { Canal = CanalComparendos.SimitIdentificacion, TipoDocumento = "NIT", NumeroDocumento = nit }, Ct);

        conexion.Solicitudes.Should().Equal(new SolicitudEstadoCuentaFcm(CanalComparendos.SimitIdentificacion, documento));
        var c = respuesta.Parciales.Single().Comparendos.Should().ContainSingle().Subject;
        (c.Numero, c.ValorTotal, c.HasPlaca, c.HasFechaNotificacion, c.HasLiquidacionImpresa, c.LiquidacionImpresa, c.HasPoseeCurso, c.PoseeCurso)
            .Should().Be(("01001000000041234568", "580000.00", false, false, true, false, true, false));
    }

    [Fact]
    public async Task Fcm_NitVacio_UsaLaListaDelEstadoDeCuenta()
    {
        var proveedor = new ProveedorFcmSimit(new ConexionFcmDePrueba("""{"multas":[]}"""), habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(new() { Canal = CanalComparendos.SimitIdentificacion, TipoDocumento = "NIT", NumeroDocumento = "900123456" }, Ct);
        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.ExitosaVacia);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("no es JSON")]
    [InlineData("""{"paramEntradaPlaca":true}""")]
    [InlineData("""{"paramEntradaPlaca":false,"multas":[]}""")]
    [InlineData("""{"paramEntradaPlaca":true,"multas":null}""")]
    [InlineData("""{"paramEntradaPlaca":true,"multas":[null]}""")]
    [InlineData("""{"paramEntradaPlaca":true,"multas":[{"numeroComparendo":"000001"},{"numeroComparendo":"---"}]}""")]
    [InlineData("""{"paramEntradaPlaca":true,"multas":[{"numeroComparendo":"000001","placa":"DEF456"}]}""")]
    public async Task Fcm_RespuestaInvalidaONoCorrespondeALaClave_EsError(string? cuerpo)
    {
        var proveedor = new ProveedorFcmSimit(new ConexionFcmDePrueba(cuerpo), habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(PorPlaca(), Ct);
        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.Error && p.TipoError == TipoErrorFuente.RespuestaInvalida
            && p.Comparendos.Count == 0);
        respuesta.HasRespuestaCruda.Should().BeFalse();
    }

    [Fact]
    public async Task Fcm_OtroTipoDeDocumento_FallaSinConsultar()
    {
        var conexion = new ConexionFcmDePrueba(null);
        var proveedor = new ProveedorFcmSimit(conexion, habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(new() { Canal = CanalComparendos.SimitIdentificacion, TipoDocumento = "CC", NumeroDocumento = "900123456" }, Ct);

        conexion.Solicitudes.Should().BeEmpty();
        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.Error);
    }

    [Theory]
    [InlineData(TipoErrorFuente.Timeout, 200, TipoErrorFuente.Timeout)]
    [InlineData(TipoErrorFuente.Red, null, TipoErrorFuente.Red)]
    [InlineData(TipoErrorFuente.Unspecified, 503, TipoErrorFuente.HttpNoExitoso)]
    public async Task Fcm_FalloDeConexion_NoUsaElCuerpoComoExito(TipoErrorFuente tipo, int? http, TipoErrorFuente esperado)
    {
        var conexion = new ConexionFcmDePrueba(Fixture("placa-vacia"), tipo, http);
        var proveedor = new ProveedorFcmSimit(conexion, habilitado: true);
        var respuesta = await proveedor.ConsultarAsync(PorPlaca(), Ct);

        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.Error && p.TipoError == esperado);
        respuesta.HasRespuestaCruda.Should().BeFalse();
    }

    [Fact]
    public async Task Fcm_Apagado_NoInvocaLaConexionAunqueExista()
    {
        var conexion = new ConexionFcmDePrueba(Fixture("placa-vacia"));
        var proveedor = new ProveedorFcmSimit(conexion, habilitado: false);
        var respuesta = await proveedor.ConsultarAsync(PorPlaca(), Ct);
        respuesta.Parciales.Should().ContainSingle(p => p.Resultado == ResultadoFuente.Error);
        conexion.Solicitudes.Should().BeEmpty();
    }

    internal static string Fixture(string nombre) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fcm", nombre + ".json"));

    private static ConsultarComparendosRequest PorPlaca() => new() { Canal = CanalComparendos.SimitPlaca, Placa = "abc123" };
}

internal sealed class ConexionFcmDePrueba(string? cuerpo, TipoErrorFuente tipo = TipoErrorFuente.Unspecified, int? http = 200) : IConexionEstadoCuentaFcm
{
    public List<SolicitudEstadoCuentaFcm> Solicitudes { get; } = [];
    public string? MotivoNoDisponible => null;

    public Task<ResultadoConexionFcm> ConsultarAsync(SolicitudEstadoCuentaFcm solicitud, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Solicitudes.Add(solicitud);
        return Task.FromResult(new ResultadoConexionFcm(cuerpo, tipo, http));
    }
}
