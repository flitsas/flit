using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Consultas.Grpc.V1;
using Flit.Flotas.Api;
using Flit.Flotas.Api.Modulos.SoloFlotas;
using Flit.Flotas.Api.Plataforma;
using Flit.Flotas.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Flotas.Tests.SoloFlotas;

/// <summary>Solo Flotas con impuesto: RUNT en memoria (propietario, organismo, modelo) → departamento del organismo → impuesto por core-consultas.</summary>
public sealed class SoloFlotasImpuestoTests
{
    private const string Base = Program.Prefijo;
    private static readonly string[] Todo = [Permisos.FlotaVer, Permisos.FlotaGestionar];
    private const string Bogota = "SECRETARIA DISTRITAL DE MOVILIDAD DE BOGOTA";

    private static DatosRunt Runt(string servicio = "Particular", string organismo = Bogota) =>
        new(organismo, 2020, servicio, "AUTOMOVIL", "MAZDA", "GASOLINA", "CC", "1020304050", "ANA PEREZ", "Bogotá", "Bogotá", "Calle 1", null, null);

    private static async Task<(ApiDePrueba Api, HttpClient C, Guid Empresa)> PrepararAsync(string placas)
    {
        var api = await ApiDePrueba.ConBaseAsync();
        if (api.Omitir is not null)
        {
            var motivo = api.Omitir;
            await api.DisposeAsync();
            Assert.Skip(motivo);
        }

        var empresa = Guid.NewGuid();
        api.Productos.Poner(empresa, "flotas");
        var c = api.Cliente(api.Token(empresa, Todo));
        (await c.PostAsJsonAsync(Base + "/flota/vehiculos", new { placas }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await c.PutAsJsonAsync(Base + "/solo-flotas", new { habilitada = true }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        return (api, c, empresa);
    }

    [Fact]
    public async Task Con_los_datos_del_RUNT_consulta_el_impuesto_y_lo_muestra_sin_guardar_el_documento()
    {
        var ct = TestContext.Current.CancellationToken;
        var (api, c, empresa) = await PrepararAsync("AAA111");
        await using var _ = api;
        using var __ = c;
        api.DatosRunt.Poner("AAA111", Runt());
        api.ImpuestoExterno.Respuesta = new ImpuestoExterno(false, "CON_DEUDA", true, 900_000m);

        var r = await c.PostAsync(Base + "/flota/consultar-impuesto-externo", null, ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("consultadas").GetInt32().Should().Be(1);
        var pedido = api.ImpuestoExterno.Pedidas.Should().ContainSingle().Subject;
        pedido.DepartamentoCodigo.Should().Be("11");
        pedido.Municipio.Should().NotBeNullOrEmpty();
        pedido.Runt.DocumentoNumero.Should().Be("1020304050");

        var lista = await c.GetFromJsonAsync<JsonElement>(Base + "/flota/vehiculos", ct);
        var imp = lista.GetProperty("filas")[0].GetProperty("impuesto");
        imp.GetProperty("estado").GetString().Should().Be("ok");
        imp.GetProperty("situacion").GetString().Should().Be("CON_DEUDA");
        imp.GetProperty("total").GetDecimal().Should().Be(900_000m);

        await using var db = api.Contexto(empresa);
        var columnas = db.Model.FindEntityType(typeof(ConsultaImpuestoExterna))!.GetProperties().Select(p => p.GetColumnName()).ToList();
        columnas.Should().NotContain(n => n.Contains("documento") || n.Contains("nombre") || n.Contains("propietario"));
        (await c.GetFromJsonAsync<JsonElement>(Base + "/solo-flotas", ct)).GetProperty("consumoHoy").GetInt32().Should().Be(2, "RUNT e impuesto");
    }

    [Fact]
    public async Task Servicio_publico_y_departamento_sin_fuente_no_consultan_el_impuesto()
    {
        var ct = TestContext.Current.CancellationToken;
        var (api, c, _) = await PrepararAsync("AAA111 BBB222");
        await using var _a = api;
        using var _c = c;
        api.DatosRunt.Poner("AAA111", Runt("Público"));
        api.DatosRunt.Poner("BBB222", Runt());
        api.ImpuestoExterno.Soportados = new HashSet<string>(["05"]);

        var r = await (await c.PostAsync(Base + "/flota/consultar-impuesto-externo", null, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        r.GetProperty("noAplica").GetInt32().Should().Be(1);
        r.GetProperty("sinCobertura").GetInt32().Should().Be(1);
        api.ImpuestoExterno.Pedidas.Should().BeEmpty();
        var lista = await c.GetFromJsonAsync<JsonElement>(Base + "/flota/vehiculos", ct);
        lista.GetProperty("filas").EnumerateArray().ToDictionary(f => f.GetProperty("placa").GetString()!, f => f.GetProperty("impuesto").GetProperty("situacion").GetString())
            .Should().Equal(new Dictionary<string, string?> { ["AAA111"] = "NO_APLICA", ["BBB222"] = "SIN_COBERTURA" });
    }

    [Fact]
    public async Task Si_el_RUNT_no_responde_no_inventa_un_resultado_y_no_se_reconsulta_de_inmediato_lo_vigente()
    {
        var ct = TestContext.Current.CancellationToken;
        var (api, c, _) = await PrepararAsync("AAA111 BBB222");
        await using var _a = api;
        using var _c = c;
        api.DatosRunt.Poner("BBB222", Runt());

        var primera = await (await c.PostAsync(Base + "/flota/consultar-impuesto-externo", null, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        primera.GetProperty("errores").GetInt32().Should().Be(1);
        primera.GetProperty("consultadas").GetInt32().Should().Be(1);
        var lista = await c.GetFromJsonAsync<JsonElement>(Base + "/flota/vehiculos", ct);
        lista.GetProperty("filas").EnumerateArray().Single(f => f.GetProperty("placa").GetString() == "AAA111").GetProperty("impuesto").GetProperty("estado").GetString().Should().Be("sin_dato");

        var runtAntes = api.DatosRunt.Llamadas;
        var segunda = await (await c.PostAsync(Base + "/flota/consultar-impuesto-externo", null, ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        segunda.GetProperty("vigentes").GetInt32().Should().Be(1);
        api.DatosRunt.Llamadas.Should().Be(runtAntes + 1, "solo la placa que falló vuelve al RUNT");
    }

    [Fact]
    public void El_resultado_del_impuesto_distingue_error_sin_cobertura_deuda_y_dato_parcial()
    {
        var caida = new ConsultarImpuestoVehicularResponse { Resultado = new ResultadoConsulta() };
        caida.Resultado.Chequeos.Add(new Chequeo { Clave = "impuesto_caida", Estado = EstadoChequeo.Error });
        FuenteImpuestoConsultas.Mapear(caida).Error.Should().BeTrue();

        var sinFuente = new ConsultarImpuestoVehicularResponse { Resultado = new ResultadoConsulta() };
        sinFuente.Resultado.Chequeos.Add(new Chequeo { Clave = FuenteImpuestoConsultas.ClaveNoSoportado, Estado = EstadoChequeo.Error });
        FuenteImpuestoConsultas.Mapear(sinFuente).Should().Be(new ImpuestoExterno(false, "SIN_COBERTURA"));

        FuenteImpuestoConsultas.Mapear(new ConsultarImpuestoVehicularResponse()).Should().Be(new ImpuestoExterno(false, "AL_DIA"));
        FuenteImpuestoConsultas.Mapear(new ConsultarImpuestoVehicularResponse { DatoParcial = true }).Situacion.Should().Be("SIN_INFORMACION");

        var deuda = new ConsultarImpuestoVehicularResponse { TieneDeuda = true, MontoInformado = true, MontoTotal = 750_000 };
        var vig = new VigenciaImpuesto { Anio = 2025, Valor = 750_000, Pagada = false };
        vig.ProcesosFiscales.Add(new ProcesoFiscalImpuesto { Descripcion = "Cobro coactivo" });
        deuda.Vigencias.Add(vig);
        FuenteImpuestoConsultas.Mapear(deuda).Should().Be(new ImpuestoExterno(false, "COACTIVO", true, 750_000m));
    }

    [Fact]
    public void El_documento_del_propietario_se_normaliza_y_el_organismo_ambiguo_no_deriva_departamento()
    {
        var nit = new PropietarioActualIntempo { IdTipoDocumento = "N", NoDocumento = "900.123.456-7".Replace(".", string.Empty, StringComparison.Ordinal) };
        FuenteDatosRuntIntempo.Documento(nit).Should().Be(("NIT", "900123456"));
        FuenteDatosRuntIntempo.Documento(new PropietarioActualIntempo { TipoDocumento = "Cédula de Ciudadanía", NoDocumento = " 123 456 " }).Should().Be(("CC", "123456"));
        FuenteDatosRuntIntempo.Documento(new PropietarioActualIntempo { TipoDocumento = "Pasaporte" }).Should().BeNull();

        var catalogo = new[]
        {
            new OrganismoTransito { Codigo = "1", NombreNorm = "TRANSITO X", DepartamentoCodigo = "05" },
            new OrganismoTransito { Codigo = "2", NombreNorm = "TRANSITO X", DepartamentoCodigo = "08" },
            new OrganismoTransito { Codigo = "3", NombreNorm = "TRANSITO Y", DepartamentoCodigo = "13" },
        }.ToLookup(o => o.NombreNorm, StringComparer.Ordinal);
        NombreOrganismo.Derivar(catalogo, "tránsito x").Should().BeNull();
        NombreOrganismo.Derivar(catalogo, "Tránsito  Y")!.DepartamentoCodigo.Should().Be("13");
        NombreOrganismo.EsServicioPublico("Público").Should().BeTrue();
        NombreOrganismo.EsServicioPublico("Particular").Should().BeFalse();
    }
}
