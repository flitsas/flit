using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15197 — enmascarado en el servidor. Datos ficticios.</summary>
public sealed class EnmascaradorContratoTests
{
    private static JsonNode? Enmascarar(string json, params string[] confiables)
    {
        using var d = JsonDocument.Parse(json);
        return EnmascaradorContrato.Enmascarar(d.RootElement, confiables);
    }

    [Fact]
    public void ConservaFormaYNombres_YReemplazaTodoValor()
    {
        var r = Enmascarar("""
            {"nombre":"Persona Ficticia","documento":1023456789,"activo":true,"nada":null,
             "direccion":{"calle":"Calle Falsa 123","estrato":4},"multas":[{"valor":980000},{"valor":1}],"vacio":[]}
            """)!.ToJsonString();

        r.Should().Be("""{"nombre":"texto de ejemplo","documento":0,"activo":false,"nada":null,"direccion":{"calle":"texto de ejemplo","estrato":0},"multas":[{"valor":0}],"vacio":[]}""");
    }

    [Theory]
    [InlineData("""{"1023456789":"x"}""")]
    [InlineData("""{"persona@correo.test":{"saldo":5}}""")]
    [InlineData("""{"Persona Ficticia":1}""")]
    [InlineData("""{"ABC123":{"ok":true}}""")]
    public void NombresDeCampoQueSonDatos_TambienSeReemplazan(string json)
    {
        var r = Enmascarar(json)!.AsObject();
        r.Select(p => p.Key).Should().Equal("campo_1");
    }

    [Fact]
    public void LosNombresDelMapeoSeConservan_SoloEnElPrimerNivel()
    {
        var r = Enmascarar("""{"Número de documento":"1023456789","otro":{"Número de documento":"9"}}""", "Número de documento")!.ToJsonString();
        var o = JsonNode.Parse(r)!.AsObject();
        o.Select(p => p.Key).Should().Equal("Número de documento", "otro");
        o["otro"]!.AsObject().Select(p => p.Key).Should().Equal("campo_1");
        r.Should().NotContain("1023456789");
    }

    [Fact]
    public void TextoSuelto_YProfundidadExcesiva_NoFiltranNada()
    {
        Enmascarar("\"Persona Ficticia\"")!.GetValue<string>().Should().Be("texto de ejemplo");
        var profundo = string.Concat(Enumerable.Repeat("{\"a\":", 20)) + "\"secreto\"" + new string('}', 20);
        Enmascarar(profundo)!.ToJsonString().Should().NotContain("secreto");
    }
}

/// <summary>HU #15197 — «Probar con un dato de ejemplo». El proveedor es simulado: nunca se llama a uno real.</summary>
public sealed class ProbarContratoTests : BaseConsulta
{
    private const string Dato = "DATO-EJEMPLO-000";
    private const string Admin = "super-1";
    private const string Personal = "Persona Ficticia Pérez";
    private const string Cuerpo = $$$"""{"persona":{"nombre":"{{{Personal}}}","cedula":1023456789},"placa":"ZZZ999"}""";
    private static readonly Guid EmpresaPruebas = Guid.Parse("99999999-9999-4999-8999-999999999999");

    private readonly RegistroCapturado _registro = new();
    private LimiteDePruebas? _limite;

    private SelloPruebaContrato Sello => new(() => Cifrador, Reloj);

    private ProbarContratoHandler Handler(IrucDb db, IProveedorConsulta? proveedor = null, bool configurado = true, TimeSpan? tiempo = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(configurado
            ? new Dictionary<string, string?> { [ProbarContratoHandler.ClaveTenant] = EmpresaPruebas.ToString(), [ProbarContratoHandler.ClaveDato] = Dato }
            : []).Build();
        var log = Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<ProbarContratoHandler>(_registro.ComoFabrica());
        return new ProbarContratoHandler(new CatalogoRepositorio(db), proveedor ?? Proveedor, _limite ??= new LimiteDePruebas(Reloj), Sello, config, Reloj, log)
        {
            TiempoMaximo = tiempo ?? TimeSpan.FromSeconds(15),
        };
    }

    private ProbarContratoSolicitud Solicitud(string campoMapeo = "persona") => new()
    {
        Codigo = "NUEVO-CONTRATO", ProveedorId = ProveedorId, Url = "https://api.proveedor.test/v1", Metodo = "POST",
        Parametros = [new ParametroSolicitud { Nombre = "cedula", Origen = "usuario", Etiqueta = "Cédula", Ubicacion = "cuerpo" }],
        Mapeo = [new CampoMapeoSolicitud { CampoProveedor = campoMapeo, CampoIruc = "Persona" }],
    };

    private async Task PrepararAsync()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        Proveedor.Respuesta = new RespuestaProveedor(true, Cuerpo, 200);
    }

    [Fact]
    public async Task PruebaExitosa_UsaLaEmpresaDePruebasYElDatoConfigurado_YEnmascaraSinGuardarNada()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();

        var r = await Handler(db).EjecutarAsync(Solicitud(), Admin, ct);

        r.Tipo.Should().Be(ResultadoPruebaContrato.Probado);
        Proveedor.Llamadas.Should().Equal((EmpresaPruebas, Dato));
        var json = JsonSerializer.Serialize(r.Valor!.Contrato);
        json.Should().NotContain(Personal).And.NotContain("1023456789").And.NotContain("ZZZ999").And.NotContain(Dato);
        var datos = r.Valor.Contrato.Contenido!["respuestaCorrecta"]!["cuerpo"]!["datos"]!;
        datos.ToJsonString().Should().Be("""{"persona":{"nombre":"texto de ejemplo","cedula":0},"placa":"texto de ejemplo"}""", "la prueba ignora el mapeo");
        r.Valor.Campos.Should().Equal(
            new CampoRespuesta("persona", "objeto"), new CampoRespuesta("persona.nombre", "texto"),
            new CampoRespuesta("persona.cedula", "numero"), new CampoRespuesta("placa", "texto"));
        r.Valor.RespuestaReal!.ToJsonString().Should().Contain("1023456789", "quien prueba ve la respuesta tal cual llegó");
        r.Valor.Contrato.Origen.Should().Be("probado");
        r.Valor.Contrato.ProbadoEn.Should().Be(Reloj.GetUtcNow());
        _registro.Todo.Should().NotContain(Personal).And.NotContain(Dato);

        await using var lectura = NuevoContexto();
        (await lectura.Servicios.CountAsync(ct)).Should().Be(1, "probar no guarda el servicio");
        (await lectura.Consumos.CountAsync(ct)).Should().Be(0, "sin historial ni cobro");
        (await lectura.Servicios.AsNoTracking().SingleAsync(ct)).ContratoOrigen.Should().Be(OrigenContrato.Teorico);
    }

    [Fact]
    public async Task SinCupo_NoTocaElContador()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        await HabilitarAsync(EmpresaPruebas);
        await using var db = NuevoContexto();
        var antes = await Contador.ObtenerAsync(EmpresaPruebas, Semilla.Servicio, ct);

        await Handler(db).EjecutarAsync(Solicitud(), Admin, ct);

        (await Contador.ObtenerAsync(EmpresaPruebas, Semilla.Servicio, ct)).Should().Be(antes);
    }

    [Theory]
    [InlineData("fallo")]
    [InlineData("excepcion")]
    [InlineData("sin-cuerpo")]
    public async Task ProveedorCaido_Da502_SinFiltrarNada_YElContratoNoCambia(string caso)
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        switch (caso)
        {
            case "fallo": Proveedor.Respuesta = new RespuestaProveedor(false, null, 500, Personal); break;
            case "excepcion": Proveedor.Lanza = new HttpRequestException($"error {Personal} {Dato}"); break;
            default: Proveedor.Respuesta = new RespuestaProveedor(true, "", 200); break;
        }
        await using var db = NuevoContexto();
        var antes = (await db.Servicios.AsNoTracking().SingleAsync(ct)).Contrato;

        var r = await Handler(db).EjecutarAsync(Solicitud(), Admin, ct);

        r.Tipo.Should().Be(ResultadoPruebaContrato.ProveedorNoResponde);
        r.Valor.Should().BeNull();
        r.Mensaje.Should().NotContain(Personal);
        _registro.Todo.Should().NotContain(Personal).And.NotContain(Dato);
        await using var lectura = NuevoContexto();
        (await lectura.Servicios.AsNoTracking().SingleAsync(ct)).Contrato.Should().Be(antes);
    }

    [Fact]
    public async Task RespuestaQueNoEsJson_NoOfreceCampos_NiAdmiteMapeoAlGuardar()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        Proveedor.Respuesta = new RespuestaProveedor(true, $"<html>{Personal}</html>", 200);
        await using var db = NuevoContexto();

        var r = await Handler(db).EjecutarAsync(Solicitud(), Admin, ct);

        r.Tipo.Should().Be(ResultadoPruebaContrato.Probado);
        r.Valor!.Campos.Should().BeEmpty();
        JsonSerializer.Serialize(r.Valor).Should().NotContain(Personal);
        var servicio = ServicioCatalogo.Crear("NUEVO-CONTRATO", "A", "C", ProveedorId, Admin, Reloj.GetUtcNow(),
            AltaServicioHandler.LeerParametros(Solicitud().Parametros), "https://api.proveedor.test/v1", "POST",
            AltaServicioHandler.LeerMapeo(Solicitud().Mapeo));
        Sello.Aplicar(servicio, r.Valor.PruebaContrato, Admin).Should().Be(SelloPruebaContrato.MensajeSinCampos);
        servicio.ContratoOrigen.Should().Be(OrigenContrato.Teorico);
    }

    private sealed class ProveedorLento : IProveedorConsulta
    {
        public async Task<RespuestaProveedor> ConsultarAsync(Proveedor proveedor, ServicioCatalogo servicio, Guid tenantId, string usuario, string dato, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), CancellationToken.None);
            return new RespuestaProveedor(true, "{}", 200);
        }
    }

    [Fact]
    public async Task ProveedorQueTarda_CortaAlVencerElTiempoMaximo()
    {
        await PrepararAsync();
        await using var db = NuevoContexto();
        new ProbarContratoHandler(null!, null!, null!, null!, null!, null!, null!).TiempoMaximo.Should().Be(TimeSpan.FromSeconds(15));

        var r = await Handler(db, new ProveedorLento(), tiempo: TimeSpan.FromMilliseconds(100))
            .EjecutarAsync(Solicitud(), Admin, TestContext.Current.CancellationToken);

        r.Tipo.Should().Be(ResultadoPruebaContrato.ProveedorNoResponde);
    }

    [Fact]
    public async Task LaOnceavaPruebaEnUnMinuto_SeRechaza_YNoLlamaAlProveedor()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();
        for (var i = 0; i < 10; i++)
            (await Handler(db).EjecutarAsync(Solicitud(), Admin, ct)).Tipo.Should().Be(ResultadoPruebaContrato.Probado);

        (await Handler(db).EjecutarAsync(Solicitud(), Admin, ct)).Tipo.Should().Be(ResultadoPruebaContrato.DemasiadasPruebas);
        Proveedor.Llamadas.Should().HaveCount(10);
        (await Handler(db).EjecutarAsync(Solicitud(), "otro-admin", ct)).Tipo.Should().Be(ResultadoPruebaContrato.Probado);

        Reloj.Avanzar(TimeSpan.FromSeconds(61));
        (await Handler(db).EjecutarAsync(Solicitud(), Admin, ct)).Tipo.Should().Be(ResultadoPruebaContrato.Probado);
    }

    [Fact]
    public async Task SinConfiguracion_OSinProveedorGuardado_NoLlamaANadie()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();

        (await Handler(db, configurado: false).EjecutarAsync(Solicitud(), Admin, ct)).Tipo.Should().Be(ResultadoPruebaContrato.NoConfigurada);
        var sinProveedor = await Handler(db).EjecutarAsync(new ProbarContratoSolicitud { Codigo = "X-1" }, Admin, ct);
        sinProveedor.Tipo.Should().Be(ResultadoPruebaContrato.Invalido);
        sinProveedor.Errores!.Keys.Should().Contain(["proveedorId", "parametros", "url", "metodo"]);
        Proveedor.Llamadas.Should().BeEmpty();
    }

    [Fact]
    public async Task GuardarConElComprobante_DejaOrigenProbadoConFecha_YSoloSiCorresponde()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        string comprobante;
        await using (var db = NuevoContexto())
            comprobante = (await Handler(db).EjecutarAsync(Solicitud(), Admin, ct)).Valor!.PruebaContrato;
        var probadoEn = Reloj.GetUtcNow();

        AltaServicioSolicitud Alta(string codigo, string campo, string? prueba) => new()
        {
            Codigo = codigo, Nombre = "Nuevo", Categoria = "Consultas", ProveedorId = ProveedorId, Url = "https://api.proveedor.test/v1",
            Metodo = "POST", Parametros = Solicitud().Parametros, Mapeo = Solicitud(campo).Mapeo, PruebaContrato = prueba,
        };
        async Task<ResultadoAlta> GuardarAsync(AltaServicioSolicitud s, string usuario)
        {
            await using var db = NuevoContexto();
            return await new AltaServicioHandler(new CatalogoRepositorio(db), null!, Reloj, Semilla.Log<AltaServicioHandler>(), Sello)
                .EjecutarAsync(s, usuario, ct);
        }

        // Otra configuración, otro usuario o un comprobante inventado: no se guarda.
        var otraConsulta = Alta("NUEVO-CONTRATO", "persona", comprobante);
        foreach (var (solicitud, usuario) in new[]
        {
            (new AltaServicioSolicitud
            {
                Codigo = otraConsulta.Codigo, Nombre = otraConsulta.Nombre, Categoria = otraConsulta.Categoria, ProveedorId = ProveedorId,
                Url = "https://api.proveedor.test/v2", Metodo = "POST", Parametros = otraConsulta.Parametros, PruebaContrato = comprobante,
            }, Admin),
            (Alta("NUEVO-CONTRATO", "persona", comprobante), "otro-admin"),
            (Alta("NUEVO-CONTRATO", "persona", Convert.ToBase64String("{\"Contrato\":\"x\"}"u8.ToArray())), Admin),
        })
        {
            var rechazado = await GuardarAsync(solicitud, usuario);
            rechazado.Tipo.Should().Be(ResultadoAltaTipo.Invalido);
            rechazado.Errores.Should().ContainKey("pruebaContrato");
        }

        // El código definitivo y el mapeo se eligen después de probar: el contrato sale de los datos sellados.
        var r = await GuardarAsync(Alta("DEFINITIVO", "persona.nombre", comprobante), Admin);

        r.Tipo.Should().Be(ResultadoAltaTipo.Publicado);
        await using var lectura = NuevoContexto();
        var guardado = await lectura.Servicios.AsNoTracking().SingleAsync(s => s.Codigo == "DEFINITIVO", ct);
        var contrato = JsonNode.Parse(guardado.Contrato!)!;
        contrato["solicitud"]!["ruta"]!.GetValue<string>().Should().EndWith("/DEFINITIVO");
        contrato["respuestaCorrecta"]!["cuerpo"]!["datos"]!.ToJsonString().Should().Be("""{"Persona":"texto de ejemplo"}""");
        guardado.ContratoOrigen.Should().Be(OrigenContrato.Probado);
        guardado.ContratoProbadoEn.Should().Be(probadoEn);
        guardado.Contrato.Should().NotContain(Personal).And.NotContain("1023456789");
    }

    [Fact]
    public async Task ComprobanteVencido_NoSirve_YElProbadoSobreviveACambiosQueNoTocanLaConsulta()
    {
        await PrepararAsync();
        var ct = TestContext.Current.CancellationToken;
        var proveedor = Flit.Iruc.Api.Catalogo.Proveedor.Crear("Prov X", "https://p.test", TipoAutenticacion.Ninguna, null, Admin, Reloj.GetUtcNow());
        var parametros = AltaServicioHandler.LeerParametros(Solicitud().Parametros);
        var servicio = ServicioCatalogo.Crear("EDIT-P", "A", "C", proveedor.Id, Admin, Reloj.GetUtcNow(), parametros, "https://p.test/v1", "POST");
        var comprobante = Sello.Sellar(servicio, Admin, """{"x":1}""", Reloj.GetUtcNow());

        Sello.Aplicar(servicio, comprobante, Admin).Should().BeNull();
        servicio.Editar("Otro nombre", "C", EstadoServicio.Inactivo, proveedor, "https://p.test/v1", "POST", parametros, [], Admin, Reloj.GetUtcNow());
        servicio.ContratoOrigen.Should().Be(OrigenContrato.Probado);
        servicio.Editar("Otro nombre", "C", EstadoServicio.Activo, proveedor, "https://p.test/v2", "POST", parametros, [], Admin, Reloj.GetUtcNow());
        servicio.ContratoOrigen.Should().Be(OrigenContrato.Teorico);

        Reloj.Avanzar(TimeSpan.FromMinutes(61));
        Sello.Aplicar(servicio, comprobante, Admin).Should().Be(SelloPruebaContrato.MensajeNoVale);
        ct.ThrowIfCancellationRequested();
    }
}

/// <summary>Épica #15134 — probar un servicio antes del alta, con un proveedor que todavía no existe.</summary>
public sealed class ProbarContratoProveedorNuevoTests : BaseConsulta
{
    private const string Admin = "super-1";
    private const string Llave = "llave-de-prueba-secreta-123";
    private const string UrlBase = "https://api.nuevo.test";

    private readonly RegistroCapturado _registro = new();

    private SelloPruebaContrato Sello => new(() => Cifrador, Reloj);

    private async Task<ResultadoContrato> ProbarAsync(IrucDb db, ProbarContratoSolicitud solicitud)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [ProbarContratoHandler.ClaveTenant] = "99999999-9999-4999-8999-999999999999",
            [ProbarContratoHandler.ClaveDato] = "DATO-EJEMPLO-000",
        }).Build();
        var log = Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<ProbarContratoHandler>(_registro.ComoFabrica());
        return await new ProbarContratoHandler(new CatalogoRepositorio(db), Proveedor, new LimiteDePruebas(Reloj), Sello, config, Reloj, log)
            .EjecutarAsync(solicitud, Admin, TestContext.Current.CancellationToken);
    }

    private static ProveedorNuevoSolicitud Nuevo(string tipo = "ApiKey", string urlBase = UrlBase, string? llave = Llave) =>
        new() { Nombre = "Proveedor Nuevo", UrlBase = urlBase, TipoAutenticacion = tipo, Credencial = llave };

    private static ProbarContratoSolicitud Solicitud(ProveedorNuevoSolicitud nuevo, Guid? proveedorId = null) => new()
    {
        ProveedorNuevo = nuevo, ProveedorId = proveedorId, Url = UrlBase + "/v1", Metodo = "GET",
        Parametros = [new ParametroSolicitud { Nombre = "placa", Origen = "usuario", Etiqueta = "Placa", Ubicacion = "url" }],
    };

    private static AltaServicioSolicitud Alta(ProveedorNuevoSolicitud nuevo, string prueba) => new()
    {
        Codigo = "CON-NUEVO", Nombre = "Nuevo", Categoria = "Consultas", ProveedorNuevo = nuevo, Url = UrlBase + "/v1", Metodo = "GET",
        Parametros = Solicitud(nuevo).Parametros, PruebaContrato = prueba,
        Mapeo = [new CampoMapeoSolicitud { CampoProveedor = "data.plate", CampoIruc = "Placa" }],
    };

    private sealed class GuardadorEspia : IGuardaCredencialProveedor
    {
        public List<string> Guardadas { get; } = [];

        public Task<(bool Guardada, string Mensaje)> GuardarAsync(Guid tenantId, Guid proveedorId, string credencial, CancellationToken ct)
        {
            Guardadas.Add(credencial);
            return Task.FromResult((true, "ok"));
        }
    }

    [Fact]
    public async Task LaCredencialDePrueba_SoloViajaAlProveedor_NoSeGuardaNiAparece()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        Proveedor.Respuesta = new RespuestaProveedor(true, """{"data":{"plate":"ZZZ999"}}""", 200);
        await using var db = NuevoContexto();

        var r = await ProbarAsync(db, Solicitud(Nuevo()));

        r.Tipo.Should().Be(ResultadoPruebaContrato.Probado);
        Proveedor.Pruebas.Should().ContainSingle().Which.Credencial.Should().Be(Llave);
        r.Valor!.Campos.Should().Equal(new CampoRespuesta("data", "objeto"), new CampoRespuesta("data.plate", "texto"));
        var respuesta = JsonSerializer.Serialize(r.Valor);
        respuesta.Should().NotContain(Llave);
        Cifrador.Descifrar(Convert.FromBase64String(r.Valor.PruebaContrato), "iruc.catalog_services.contrato-probado")
            .Should().NotContain(Llave, "el comprobante no lleva la credencial");
        _registro.Todo.Should().NotContain(Llave);
        Solicitud(Nuevo()).ToString().Should().NotContain(Llave);

        await using var lectura = NuevoContexto();
        (await lectura.Proveedores.CountAsync(ct)).Should().Be(0, "probar no crea el proveedor");
        (await lectura.Servicios.CountAsync(ct)).Should().Be(0);
    }

    [Theory]
    [InlineData("fallo")]
    [InlineData("excepcion")]
    public async Task SiElProveedorFalla_LaCredencialDePruebaNoSaleEnMensajesNiLogs(string caso)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        if (caso == "fallo")
            Proveedor.Respuesta = new RespuestaProveedor(false, null, 401, Llave);
        else
            Proveedor.Lanza = new HttpRequestException("error " + Llave);
        await using var db = NuevoContexto();

        var r = await ProbarAsync(db, Solicitud(Nuevo()));

        r.Tipo.Should().Be(ResultadoPruebaContrato.ProveedorNoResponde);
        r.Mensaje.Should().NotContain(Llave);
        _registro.Todo.Should().NotContain(Llave);
    }

    [Fact]
    public async Task SinAutenticacion_NoViajaCredencial_YAmbosProveedoresSeRechazan()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await using var db = NuevoContexto();

        (await ProbarAsync(db, Solicitud(Nuevo("Ninguna", llave: null)))).Tipo.Should().Be(ResultadoPruebaContrato.Probado);
        Proveedor.Pruebas.Should().ContainSingle().Which.Credencial.Should().BeNull();

        var ambos = await ProbarAsync(db, Solicitud(Nuevo(), Guid.NewGuid()));
        ambos.Errores!.Keys.Should().Contain("proveedor");
        var sinLlave = await ProbarAsync(db, Solicitud(Nuevo(llave: null)));
        sinLlave.Errores!.Keys.Should().Contain("proveedorNuevo.credencial");
        Proveedor.Llamadas.Should().HaveCount(1);
    }

    [Fact]
    public async Task ElComprobanteSirveAlPublicarConElProveedorNuevo_YNoSiCambiaSuUrlOAutenticacion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        Proveedor.Respuesta = new RespuestaProveedor(true, """{"data":{"plate":"ZZZ999"}}""", 200);
        await using var db = NuevoContexto();
        var prueba = (await ProbarAsync(db, Solicitud(Nuevo()))).Valor!.PruebaContrato;
        var guardador = new GuardadorEspia();

        async Task<ResultadoAlta> GuardarAsync(ProveedorNuevoSolicitud nuevo)
        {
            await using var contexto = NuevoContexto();
            return await new AltaServicioHandler(new CatalogoRepositorio(contexto), guardador, Reloj, Semilla.Log<AltaServicioHandler>(), Sello)
                .EjecutarAsync(Alta(nuevo, prueba), Admin, ct);
        }

        foreach (var cambiado in new[] { Nuevo("Bearer"), Nuevo(urlBase: "https://otro.nuevo.test") })
            (await GuardarAsync(cambiado)).Errores.Should().ContainKey("pruebaContrato");
        guardador.Guardadas.Should().BeEmpty();

        var r = await GuardarAsync(Nuevo());

        r.Tipo.Should().Be(ResultadoAltaTipo.Publicado);
        r.Servicio!.ContratoOrigen.Should().Be(OrigenContrato.Probado);
        JsonNode.Parse(r.Servicio.Contrato!)!["respuestaCorrecta"]!["cuerpo"]!["datos"]!.ToJsonString()
            .Should().Be("""{"Placa":"texto de ejemplo"}""");
    }

    [Fact]
    public void Campos_NoEntraEnListas_NiOfreceNombresQueSonDatos()
    {
        using var json = JsonDocument.Parse("""
            {"data":{"items":[{"a":1}],"ok":true,"nada":null},"1023456789":{"x":1},"persona@correo.test":1,"con espacio":2,"año":3}
            """);

        EnmascaradorContrato.Campos(json.RootElement).Should().Equal(
            new CampoRespuesta("data", "objeto"), new CampoRespuesta("data.items", "lista"),
            new CampoRespuesta("data.ok", "sino"), new CampoRespuesta("data.nada", "nulo"));
    }
}

/// <summary>HU #15197 — la ruta es solo del Super Admin.</summary>
public sealed class ProbarContratoPermisoTests
{
    [Fact]
    public void Cliente_NoCumpleLaPoliticaDeLaRuta()
    {
        var cliente = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim("sub", "usuario-1"), new System.Security.Claims.Claim("tenant_id", Semilla.ClienteA.ToString())], "test"));
        Flit.Iruc.Api.Seguridad.PoliticaSuperAdmin.Cumple(cliente).Should().BeFalse();
    }
}
