using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Fuente de prueba: cada clave responde lo que la prueba le diga y cuenta las llamadas.</summary>
public sealed class FuenteDePrueba : IFuenteComparendos
{
    public ConcurrentDictionary<string, Func<RespuestaFuente>> Respuestas { get; } = new();
    public ConcurrentDictionary<string, int> Llamadas { get; } = new();

    public ConcurrentDictionary<string, string> ProveedorUsado { get; } = new();
    public Func<ClaveConsulta, CancellationToken, Task>? AntesDeResponderAsync { get; set; }

    /// <summary>Por qué empresa se pidió cada clave (la metadata x-flit-tenant-id hacia core-consultas).</summary>
    public ConcurrentDictionary<string, Guid> EmpresaUsada { get; } = new();

    public Task<IReadOnlyList<ProveedorFuente>> ProveedoresAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProveedorFuente>>([
            new ProveedorFuente("prueba", "Fuente de prueba", [CanalIngesta.SimitNit, CanalIngesta.SimitPlaca, CanalIngesta.MunicipalNit, CanalIngesta.MunicipalPlaca], true, null),
            new ProveedorFuente("verifik_simit", "Verifik", [CanalIngesta.SimitNit], true, null),
            new ProveedorFuente("smartcloud", "SmartCloud", [CanalIngesta.SimitNit], true, null),
            new ProveedorFuente("otra", "Otra fuente de prueba", [CanalIngesta.SimitNit], true, null),
            new ProveedorFuente("sin_contrato", "Sin contrato", [CanalIngesta.SimitNit], false, "Falta el contrato."),
        ]);

    public async Task<RespuestaFuente> ConsultarAsync(ClaveConsulta clave, string proveedor, Guid empresa, CancellationToken ct)
    {
        Llamadas.AddOrUpdate($"{clave.Canal}:{clave.Clave}", 1, (_, n) => n + 1);
        ProveedorUsado[$"{clave.Canal}:{clave.Clave}"] = proveedor;
        EmpresaUsada[$"{clave.Canal}:{clave.Clave}"] = empresa;
        if (AntesDeResponderAsync is { } antes)
            await antes(clave, ct);
        return Respuestas.TryGetValue($"{clave.Canal}:{clave.Clave}", out var r) ? r() : RespuestaFuente.Exitosa([]);
    }
}

public class ApiConFuente : ApiDePrueba
{
    public FuenteDePrueba Fuente { get; } = new();

    /// <summary>La API de contratos simulada, salvo las placas con respuesta propia (HU #13712: Renting sin documento).</summary>
    public ConcurrentDictionary<string, Flit.Comparendos.Api.Modulos.Contraventor.RespuestaContrato> Contratos { get; } = new();

    /// <summary>
    /// GDC puntos 19 y «sin hora»: respuesta por placa y hora («PLACA HH:mm»), que gana sobre <see cref="Contratos"/>, y
    /// cada consulta recibida (placa, fecha, hora) para verificar lo que se envía.
    /// </summary>
    public ConcurrentDictionary<string, Flit.Comparendos.Api.Modulos.Contraventor.RespuestaContrato> ContratosPorHora { get; } = new();

    public ConcurrentQueue<(string Placa, DateOnly Fecha, TimeOnly? Hora)> ConsultasContratos { get; } = new();

    /// <summary>Lo que responde «Probar conexión» (HU #13843).</summary>
    public Flit.Comparendos.Api.Modulos.Contraventor.PruebaContratos Prueba { get; set; } = new(true, null, null, 120, true, "buzon.pruebas@flitsas.com", false);

    protected override void Reemplazar(IServiceCollection services)
    {
        services.AddSingleton<IFuenteComparendos>(Fuente);
        services.AddScoped<Flit.Comparendos.Api.Modulos.Contraventor.IApiContratos>(_ => new ContratosDePrueba(this));
    }

    private sealed class ContratosDePrueba(ApiConFuente api) : Flit.Comparendos.Api.Modulos.Contraventor.IApiContratos
    {
        public Task<Flit.Comparendos.Api.Modulos.Contraventor.PruebaContratos> ProbarAsync(CancellationToken ct) => Task.FromResult(api.Prueba);

        public Task<Flit.Comparendos.Api.Modulos.Contraventor.RespuestaContrato> ConsultarAsync(Guid tenantId, string placa, DateOnly fecha, TimeOnly? hora, CancellationToken ct)
        {
            api.ConsultasContratos.Enqueue((placa, fecha, hora));
            if (hora is { } h && api.ContratosPorHora.TryGetValue($"{placa} {h:HH:mm}", out var porHora))
                return Task.FromResult(porHora);
            return api.Contratos.TryGetValue(placa, out var r) ? Task.FromResult(r)
                : new Flit.Comparendos.Api.Modulos.Contraventor.ApiContratosSimulada().ConsultarAsync(tenantId, placa, fecha, hora, ct);
        }
    }

    public async Task<Guid> CicloAsync(CanalIngesta canal, Guid? empresa = null)
    {
        await ConfigurarConsultasAsync();
        await using var scope = App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CicloDeIngesta>().EjecutarAsync(canal, empresa is null ? Disparo.Programado : Disparo.Manual, empresa, null, CancellationToken.None);
    }

    /// <summary>
    /// HU #13521: toda empresa que monitorea algo y no tiene configuración de consultas queda con los cuatro canales
    /// encendidos con la fuente de prueba y activa (las pruebas de ingesta no son sobre el configurador).
    /// </summary>
    public Task ConfigurarConsultasAsync() => EnDbAsync(async db =>
    {
        var conConfig = await db.ConfiguracionesConsultas.Select(c => c.TenantId).ToListAsync();
        var tenants = (await db.IdentificacionesMonitoreadas.Select(n => n.TenantId).Distinct().ToListAsync())
            .Concat(await db.PlacasMonitoreadas.Select(p => p.TenantId).Distinct().ToListAsync()).Distinct().Except(conConfig).ToList();
        foreach (var t in tenants)
        {
            db.ConfiguracionesConsultas.Add(new ConfiguracionConsultas { TenantId = t, Estado = EstadoConfiguracionConsultas.Activa, CreadoEn = DateTimeOffset.UtcNow });
            foreach (var c in new[] { CanalIngesta.SimitNit, CanalIngesta.SimitPlaca, CanalIngesta.MunicipalNit, CanalIngesta.MunicipalPlaca })
            {
                db.ConfiguracionConsultaCanales.Add(new ConfiguracionConsultaCanal
                {
                    Id = Guid.NewGuid(), TenantId = t, Canal = c, Encendido = true, Proveedor = "prueba", Horas = ["07:00"], CreadoEn = DateTimeOffset.UtcNow,
                });
            }
        }

        await db.SaveChangesAsync();
    });
}

/// <summary>HU #13460 (trabajos y ciclos) y HU #13461 (reconciliación).</summary>
public sealed class IngestaTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static ItemFuente Item(string numero, decimal valor = 604100m, DateOnly? notificacion = null, string estado = "PENDIENTE") => new()
    {
        Numero = numero,
        Placa = "ABC123",
        CodigoInfraccion = "C29",
        FechaImposicion = new DateOnly(2026, 9, 25),
        FechaNotificacion = notificacion ?? new DateOnly(2026, 10, 1),
        EsFotomulta = true,
        Secretaria = "SECRETARIA DISTRITAL DE MOVILIDAD DE BOGOTA",
        ValorTotal = valor,
        EstadoFuente = estado,
    };

    private async Task<Guid> EmpresaConNit(string nit)
    {
        var empresa = Guid.NewGuid();
        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]))
            .PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, TestContext.Current.CancellationToken);
        r.EnsureSuccessStatusCode();
        return empresa;
    }

    private Task<Comparendo?> Comparendo(Guid empresa, string numero) =>
        api.EnDbAsync(db => db.Comparendos.AsNoTracking().FirstOrDefaultAsync(c => c.TenantId == empresa && c.NumeroNormalizado == numero));

    [Fact]
    public async Task HU13460_ClaveCompartida_SeConsultaUnaVezPorVariante_YLlegaAAmbas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConNit("800197268");
        var b = await EmpresaConNit("800197268-4");
        api.Fuente.Respuestas["SimitNit:800197268"] = () => RespuestaFuente.Exitosa([Item("11001000000000001")]);

        await api.CicloAsync(CanalIngesta.SimitNit);

        api.Fuente.Llamadas["SimitNit:800197268"].Should().Be(1);
        api.Fuente.Llamadas["SimitNit:8001972684"].Should().Be(1);
        // El ciclo corre en segundo plano: la empresa va explícita, una fija para la clave compartida.
        api.Fuente.EmpresaUsada["SimitNit:800197268"].Should().Be(a.CompareTo(b) < 0 ? a : b);
        (await Comparendo(a, "11001000000000001")).Should().NotBeNull();
        (await Comparendo(b, "11001000000000001")).Should().NotBeNull();
    }

    [Fact]
    public async Task VariantesDelNit_MismoComparendo_SeReparteUnaSolaVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "900197269";
        const string numero = "11001000000041236969";
        var empresa = await EmpresaConNit(nit);
        foreach (var variante in Flit.Comparendos.Domain.Identificadores.Nit.Variantes(nit))
            api.Fuente.Respuestas[$"SimitNit:{variante}"] = () => RespuestaFuente.Exitosa([Item(numero)]);

        var ciclo = await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var log = await api.EnDbAsync(db => db.LogMigracion.SingleAsync(l => l.CicloId == ciclo && l.TenantId == empresa));
        (log.CantidadObtenidas, log.CantidadNuevas, log.Resultado).Should().Be((1, 1, ResultadoCiclo.Exitoso));
        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa && c.Numero == numero))).Should().Be(1);
    }

    [Fact]
    public async Task HU13461_AC1_Nuevo_SeCreaConPlazosOtYTimeline()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900111222");
        api.Fuente.Respuestas["SimitNit:900111222"] = () => RespuestaFuente.Exitosa([Item("C-0001")]);

        var ciclo = await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var registro = await api.EnDbAsync(db => db.CiclosIngesta.SingleAsync(x => x.Id == ciclo));
        registro.MensajeError.Should().BeNull();

        var c = await Comparendo(empresa, "C0001");
        c.Should().NotBeNull();
        c!.EstadoGestion.Should().Be(EstadoGestion.SinGestion);
        c.FechaLimiteGestion.Should().Be(new DateOnly(2026, 10, 19));
        c.OrganismoTransitoId.Should().Be(Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001"));
        var eventos = await api.EnDbAsync(db => db.Timeline.Where(t => t.ComparendoId == c.Id).Select(t => t.Tipo).ToListAsync());
        eventos.Should().Contain([TipoEventoTimeline.Ingreso, TipoEventoTimeline.PlazosCalculados]);
        var log = await api.EnDbAsync(db => db.LogMigracion.SingleAsync(l => l.CicloId == ciclo && l.TenantId == empresa));
        log.CantidadNuevas.Should().Be(1);
        log.Resultado.Should().Be(ResultadoCiclo.Exitoso);
    }

    [Fact]
    public async Task HU13461_AC2_CambioDeCampos_SeSobrescribeConHistorialYRecalculaPlazos()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900222333");
        api.Fuente.Respuestas["SimitNit:900222333"] = () => RespuestaFuente.Exitosa([Item("C-0002")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        api.Fuente.Respuestas["SimitNit:900222333"] = () => RespuestaFuente.Exitosa([Item("C-0002", 700000m, new DateOnly(2026, 10, 5), "COBRO COACTIVO")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var c = (await Comparendo(empresa, "C0002"))!;
        c.ValorTotal.Should().Be(700000m);
        c.FechaNotificacion.Should().Be(new DateOnly(2026, 10, 5));
        c.FechaLimiteGestion.Should().Be(new DateOnly(2026, 10, 21));
        c.EnCobroCoactivo.Should().BeTrue();
        var campos = await api.EnDbAsync(db => db.ComparendoCambios.Where(x => x.ComparendoId == c.Id).Select(x => x.Campo).ToListAsync());
        campos.Should().Contain(["valor_total", "fecha_notificacion", "estado_fuente"]);
        var eventos = await api.EnDbAsync(db => db.Timeline.Where(t => t.ComparendoId == c.Id).Select(t => t.Tipo).ToListAsync());
        eventos.Should().Contain([TipoEventoTimeline.DatosActualizados, TipoEventoTimeline.CobroCoactivoDetectado]);
        eventos.Count(e => e == TipoEventoTimeline.PlazosCalculados).Should().Be(2);
    }

    [Theory]
    [InlineData("900222401", "Cobro coactivo", null)]
    [InlineData("900222402", null, "070")]
    public async Task HU15036_AC3_SoloCambiaLaCarteraOElNumeroDeCoactivo_DetectaElCobroYLoRegistra(string nit, string? cartera, string? numeroCoactivo)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit(nit);
        var numero = $"C-{nit[^4..]}";
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item(numero)]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, numero.Replace("-", string.Empty, StringComparison.Ordinal)))!.EnCobroCoactivo.Should().BeFalse();

        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item(numero) with { EstadoCartera = cartera, NumeroCoactivo = numeroCoactivo }]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var c = (await Comparendo(empresa, numero.Replace("-", string.Empty, StringComparison.Ordinal)))!;
        (c.EnCobroCoactivo, c.EstadoFuente, c.EstadoCartera, c.NumeroCoactivo).Should().Be((true, "PENDIENTE", cartera, numeroCoactivo), "estado_fuente no cambió");
        var campos = await api.EnDbAsync(db => db.ComparendoCambios.Where(x => x.ComparendoId == c.Id).Select(x => x.Campo).ToListAsync());
        campos.Should().ContainSingle().Which.Should().Be(cartera is null ? "numero_coactivo" : "estado_cartera");
        var eventos = await api.EnDbAsync(db => db.Timeline.Where(t => t.ComparendoId == c.Id).Select(t => t.Tipo).ToListAsync());
        eventos.Should().Contain(TipoEventoTimeline.CobroCoactivoDetectado);

        // La cartera sale del coactivo (el número se conserva, ausente no borra): la marca se apaga y queda registrado.
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item(numero) with { EstadoCartera = "Pendiente de pago" }]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, numero.Replace("-", string.Empty, StringComparison.Ordinal)))!.EnCobroCoactivo.Should().BeFalse();
        (await api.EnDbAsync(db => db.Timeline.CountAsync(t => t.ComparendoId == c.Id && t.Tipo == TipoEventoTimeline.CobroCoactivoDetectado))).Should().Be(2);
    }

    [Fact]
    public async Task HU15036_AC5_MismoItemSinCamposNuevos_NoReescribeLaFotoNiRegistraCambios()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900222403");
        api.Fuente.Respuestas["SimitNit:900222403"] = () => RespuestaFuente.Exitosa([Item("C-2403")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var c = (await Comparendo(empresa, "C2403"))!;
        var antes = await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.ComparendoId == c.Id).Select(f => new { f.HashDatos, f.DatosNormalizados }).SingleAsync());

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var despues = await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.ComparendoId == c.Id).Select(f => new { f.HashDatos, f.DatosNormalizados }).SingleAsync());
        despues.Should().Be(antes);
        antes.DatosNormalizados.Should().NotContainAny("numeroCoactivo", "estadoCartera", "estadoPago", "poseeCurso");
        (await api.EnDbAsync(db => db.ComparendoCambios.CountAsync(x => x.ComparendoId == c.Id))).Should().Be(0);
    }

    [Fact]
    public async Task HU13461_AC3_ErrorDeFuente_NoTocaNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900333444");
        api.Fuente.Respuestas["SimitNit:900333444"] = () => RespuestaFuente.Exitosa([Item("C-0003")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        api.Fuente.Respuestas["SimitNit:900333444"] = () => RespuestaFuente.Error(TipoErrorFuente.HttpNoExitoso, "500", 500);
        var ciclo = await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await Comparendo(empresa, "C0003"))!.Activo.Should().BeTrue();
        var log = await api.EnDbAsync(db => db.LogMigracion.SingleAsync(l => l.CicloId == ciclo && l.TenantId == empresa));
        log.Resultado.Should().Be(ResultadoCiclo.Parcial, "una de las dos variantes falló: no se reconcilia");
    }

    [Fact]
    public async Task HU13461_AC4_DesapareceConDpEnviado_InactivoYDpFavorable()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900444555");
        api.Fuente.Respuestas["SimitNit:900444555"] = () => RespuestaFuente.Exitosa([Item("C-0004")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var c = (await Comparendo(empresa, "C0004"))!;
        await api.EnDbAsync(async db =>
        {
            db.DerechosPeticion.Add(new DerechoPeticion
            {
                Id = Guid.NewGuid(), TenantId = empresa, ComparendoId = c.Id, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(),
                Radicado = $"DP-2026-{Random.Shared.Next(999999):D6}", OrganismoTransitoId = Guid.NewGuid(), DocumentoArchivoId = Guid.NewGuid(),
                EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Enviado, EnviadoPor = Guid.NewGuid(), CreadoEn = DateTimeOffset.UtcNow,
            });
            await db.Comparendos.Where(x => x.Id == c.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.EstadoGestion, EstadoGestion.DpEnviado));
            await db.SaveChangesAsync();
        });

        api.Fuente.Respuestas["SimitNit:900444555"] = () => RespuestaFuente.Exitosa([]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        c = (await Comparendo(empresa, "C0004"))!;
        c.Activo.Should().BeFalse();
        c.MotivoInactivacion.Should().Be(MotivoInactivacion.DesaparecidoFuente);
        c.EstadoGestion.Should().Be(EstadoGestion.RespuestaOt);
        var dp = await api.EnDbAsync(db => db.DerechosPeticion.SingleAsync(d => d.ComparendoId == c.Id));
        dp.RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar, "Frente 2: no es éxito hasta confirmarse");
        dp.RespuestaOrigen.Should().Be(OrigenRespuestaOt.AutomaticaDesaparicion);
    }

    [Fact]
    public async Task HU13461_GuardaLaIdentificacionConsultada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900444666");
        api.Fuente.Respuestas["SimitNit:900444666"] = () => RespuestaFuente.Exitosa([Item("C-0044")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, "C0044"))!.NitConsultado.Should().Be("900444666", "la bandeja y el export muestran qué identificación lo trajo");
    }

    [Fact]
    public async Task HU13462_LaRespuestaSoloSeGuardaSiLaConsultaFalla_EnLaBaseYRecortada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900444888");
        api.Fuente.Respuestas["SimitNit:900444888"] = () => RespuestaFuente.Exitosa([Item("C-0888")], cuerpo: "<xml>respuesta completa</xml>");
        var exitosa = await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        api.Fuente.Respuestas["SimitNit:900444888"] = () => RespuestaFuente.Error(TipoErrorFuente.HttpNoExitoso, "La fuente respondió 502.", 502, cuerpo: new string('x', 5000));
        var fallida = await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var consultas = await api.EnDbAsync(db => db.ConsultasFuente.Where(c => c.ClaveConsultada == "900444888").ToDictionaryAsync(c => c.CicloId, c => c.RespuestaError));
        consultas[exitosa].Should().BeNull("de una consulta exitosa no se guarda la respuesta: los comparendos ya quedan con sus datos");
        consultas[fallida].Should().HaveLength(ConsultaFuente.MaxRespuestaError, "de la fallida queda el comienzo, para diagnosticar");
        (await api.EnDbAsync(db => db.Archivos.AnyAsync(a => a.Dominio == "respuesta_fuente"))).Should().BeFalse("las respuestas de las fuentes no van al file-manager");
    }

    [Fact]
    public async Task HU13467_MunicipioDesactivado_NoSeProcesa()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900444777");
        await api.EnDbAsync(async db =>
        {
            db.MunicipiosFuente.AddRange(
                new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = "PRB-ACT", Nombre = "Municipio activo de prueba", Activo = true },
                new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = "PRB-INA", Nombre = "Municipio desactivado de prueba", Activo = false });
            await db.SaveChangesAsync();
        });
        api.Fuente.Respuestas["MunicipalNit:900444777"] = () => new RespuestaFuente(
        [
            new ResultadoParcial("PRB-ACT", ResultadoConsulta.ExitosaConDatos, [Item("M-0001")]),
            new ResultadoParcial("PRB-INA", ResultadoConsulta.ExitosaConDatos, [Item("M-0002")]),
        ], 200, 10, null);

        await api.CicloAsync(CanalIngesta.MunicipalNit, empresa);

        (await Comparendo(empresa, "M0001")).Should().NotBeNull();
        (await Comparendo(empresa, "M0002")).Should().BeNull("el SuperAdmin desactivó ese municipio en el parametrizador");
    }

    [Fact]
    public async Task HU13467_UnMunicipioQueFallaEnTodasLasClaves_ElCicloEsParcialYEntraLoDemas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900444666");
        await api.EnDbAsync(async db =>
        {
            db.MunicipiosFuente.AddRange(
                new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = "PRB-OK", Nombre = "Municipio que responde", Activo = true },
                new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = "PRB-SSL", Nombre = "Municipio con el certificado vencido", Activo = true });
            await db.SaveChangesAsync();
        });

        // Como Cali en la API municipal real: falla en cada clave, y el otro municipio sí trae sus comparendos.
        foreach (var variante in Flit.Comparendos.Domain.Identificadores.Nit.Variantes("900444666"))
        {
            api.Fuente.Respuestas[$"MunicipalNit:{variante}"] = () => new RespuestaFuente(
            [
                new ResultadoParcial("PRB-OK", ResultadoConsulta.ExitosaConDatos, [Item("M-0101")]),
                new ResultadoParcial("PRB-SSL", ResultadoConsulta.Error, [], TipoErrorFuente.Red, "The SSL connection could not be established"),
            ], 200, 10, null);
        }

        var ciclo = await api.CicloAsync(CanalIngesta.MunicipalNit, empresa);

        (await Comparendo(empresa, "M0101")).Should().NotBeNull("lo que respondió el otro municipio entra");
        (await api.EnDbAsync(db => db.CiclosIngesta.SingleAsync(c => c.Id == ciclo))).Resultado
            .Should().Be(ResultadoCiclo.Parcial, "todas las claves tienen un municipio con error, pero entró información: no es «Fallido»");
    }

    [Fact]
    public async Task HU13461_Reaparece_SeReactivaSalvoInactivadoPorOperador()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900555666");
        api.Fuente.Respuestas["SimitNit:900555666"] = () => RespuestaFuente.Exitosa([Item("C-0005"), Item("C-0006")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        api.Fuente.Respuestas["SimitNit:900555666"] = () => RespuestaFuente.Exitosa([]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var operador = (await Comparendo(empresa, "C0006"))!;
        await api.EnDbAsync(db => db.Comparendos.Where(x => x.Id == operador.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.MotivoInactivacion, MotivoInactivacion.InactivadoOperador)));

        api.Fuente.Respuestas["SimitNit:900555666"] = () => RespuestaFuente.Exitosa([Item("C-0005"), Item("C-0006")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await Comparendo(empresa, "C0005"))!.Activo.Should().BeTrue();
        (await Comparendo(empresa, "C0006"))!.Activo.Should().BeFalse();
        (await api.EnDbAsync(db => db.Timeline.AnyAsync(t => t.ComparendoId == operador.Id && t.Tipo == TipoEventoTimeline.ReaparecioInactivoOperador))).Should().BeTrue();
    }

    [Fact]
    public async Task HU13461_OtroCanal_EsFuenteAdicionalYNoPisaLaPrincipal()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900666777");
        await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]))
            .PostAsJsonAsync("/api/v1/comparendos/monitoreo/placas", new { placas = new[] { "ABC123" } }, TestContext.Current.CancellationToken);
        api.Fuente.Respuestas["SimitNit:900666777"] = () => RespuestaFuente.Exitosa([Item("C-0007")]);
        api.Fuente.Respuestas["SimitPlaca:ABC123"] = () => RespuestaFuente.Exitosa([Item("C-0007", 999999m)]);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        await api.CicloAsync(CanalIngesta.SimitPlaca, empresa);

        var c = (await Comparendo(empresa, "C0007"))!;
        c.FuentePrincipal.Should().Be(CanalIngesta.SimitNit);
        c.ValorTotal.Should().Be(604100m);
        (await api.EnDbAsync(db => db.ComparendoFuentes.CountAsync(f => f.ComparendoId == c.Id))).Should().Be(2);
    }

    [Fact]
    public async Task HU13460_Trabajos_CronInvalidoSeRechazaYManualQuedaAuditado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

        (await super.PatchAsJsonAsync("/api/v1/comparendos/admin/ingesta/trabajos/ReporteSemanal", new { expresionCron = "99 * * * *" }, ct))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var ok = await super.PatchAsJsonAsync("/api/v1/comparendos/admin/ingesta/trabajos/ReporteSemanal", new { expresionCron = "0 6,12 * * 1-5" }, ct);
        (await ok.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("expresionCron").GetString().Should().Be("0 6,12 * * 1-5");

        // HU #13521: sin el canal configurado no hay ejecución manual; con él (aun en borrador) sí.
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa && c.Canal == CanalIngesta.MunicipalPlaca).ExecuteDeleteAsync(ct));
        var sin = await super.PostAsJsonAsync("/api/v1/comparendos/admin/ingesta/ejecutar", new { canal = "MunicipalPlaca", empresaId = empresa }, ct);
        sin.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await sin.Content.ReadAsStringAsync(ct)).Should().Contain("CONSULTA_NO_HABILITADA");
        await ComparendosDePrueba.ConsultasActivasAsync(api, empresa);
        (await super.PostAsJsonAsync("/api/v1/comparendos/admin/ingesta/ejecutar", new { canal = "MunicipalPlaca", empresaId = empresa }, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.AnyAsync(a => a.Accion == "EJECUTAR_MANUAL" && a.TenantId == empresa, ct))).Should().BeTrue();
    }

    [Fact]
    public async Task HU13815_EjecutarAMano_SoloSuperAdmin_YQuedaComoUltimaEjecucion()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = Guid.NewGuid(); // sin configuración: el reintento corre y no encuentra nada que hacer
        await api.EnDbAsync(db => db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.ReintentoContraventor)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UltimaEjecucionEn, (DateTimeOffset?)null), ct));
        var ruta = $"/api/v1/comparendos/admin/ingesta/trabajos/ReintentoContraventor/ejecutar?empresaId={empresa}";

        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar])).PostAsync(ruta, null, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.AnyAsync(a => a.Accion == "EJECUTAR_MANUAL" && a.TenantId == empresa, ct))).Should().BeFalse();

        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true)).PostAsync(ruta, null, ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        // En las pruebas los trabajos en segundo plano están apagados: se toma la solicitud de la cola y se procesa aquí.
        var cola = api.App.Services.GetRequiredService<Flit.Comparendos.Api.Modulos.Trabajos.ColaTrabajos>();
        Flit.Comparendos.Api.Modulos.Trabajos.SolicitudTrabajo? solicitud = null;
        await foreach (var s in cola.LeerAsync(ct))
        {
            if (s.Tipo == TipoTrabajo.ReintentoContraventor && s.TenantId == empresa)
            {
                solicitud = s;
                break;
            }
        }

        solicitud!.Disparo.Should().Be(Disparo.Manual);
        var procesador = ActivatorUtilities.CreateInstance<Flit.Comparendos.Api.Modulos.Trabajos.ProcesadorTrabajos>(api.App.Services);
        await procesador.ProcesarAsync(solicitud, ct);
        var ultima = await api.EnDbAsync(db => db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.ReintentoContraventor).Select(t => t.UltimaEjecucionEn).SingleAsync(ct));
        ultima.Should().NotBeNull("al terminar, la ejecución manual se ve en la tabla como la última");
    }

    // ── HU #15219 · fuente municipal ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Una empresa que vigila una clave municipal (por NIT o por placa); devuelve la llave con que se le fijan respuestas.</summary>
    private async Task<(Guid Empresa, string Llave)> EmpresaMunicipal(CanalIngesta canal, string clave)
    {
        if (canal == CanalIngesta.MunicipalNit)
            return (await EmpresaConNit(clave), $"{canal}:{clave}");
        var empresa = Guid.NewGuid();
        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]))
            .PostAsJsonAsync("/api/v1/comparendos/monitoreo/placas", new { placas = new[] { clave } }, TestContext.Current.CancellationToken);
        r.EnsureSuccessStatusCode();
        return (empresa, $"{canal}:{clave}");
    }

    private void Responde(string llave, params string[] numeros) =>
        api.Fuente.Respuestas[llave] = () => RespuestaFuente.Exitosa([.. numeros.Select(n => Item(n))]);

    /// <summary>Un ciclo programado (el que suma ausencias) y su registro para la empresa.</summary>
    private async Task<LogMigracion> Programado(CanalIngesta canal, Guid empresa) => await Registro(await api.CicloAsync(canal), empresa);

    private async Task<LogMigracion> Manual(CanalIngesta canal, Guid empresa) => await Registro(await api.CicloAsync(canal, empresa), empresa);

    private Task<LogMigracion> Registro(Guid ciclo, Guid empresa) =>
        api.EnDbAsync(db => db.LogMigracion.AsNoTracking().SingleAsync(l => l.CicloId == ciclo && l.TenantId == empresa));

    private Task<ComparendoFuente> Foto(Guid empresa, string numero) =>
        api.EnDbAsync(async db =>
        {
            var id = await db.Comparendos.Where(c => c.TenantId == empresa && c.NumeroNormalizado == numero).Select(c => c.Id).SingleAsync();
            return await db.ComparendoFuentes.AsNoTracking().SingleAsync(f => f.ComparendoId == id);
        });

    private Task<int> Activos(Guid empresa) => api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa && c.Activo));

    private async Task AceptarAusencias(Guid log)
    {
        using var r = await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true))
            .PostAsync($"/api/v1/comparendos/admin/log-migracion/{log}/aceptar-ausencias", null, TestContext.Current.CancellationToken);
        r.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    /// <summary>Lo que responde la fuente municipal a un documento que no tiene registrado: «base» y «detalle» vacíos.</summary>
    private static RespuestaFuente NoRegistrado() =>
        RespuestaFuente.Error(TipoErrorFuente.RespuestaInvalida, "La API municipal no tiene registrado ese documento.", 200) with { DocumentoNoRegistrado = true };

    private static string ConDigito(string nit) => Flit.Comparendos.Domain.Identificadores.Nit.Variantes(nit)[1];

    [Fact]
    public async Task HU15219_AC1_NitConDigitoNoRegistrado_NoEsError_YElMunicipalSigueInactivando()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "901521921";
        const string municipio = "PRB-DV";
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        await api.EnDbAsync(async db =>
        {
            db.MunicipiosFuente.Add(new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = municipio, Nombre = "Municipio de la prueba del dígito", Activo = true });
            await db.SaveChangesAsync();
        });
        try
        {
            var activos = await api.EnDbAsync(db => db.MunicipiosFuente.Where(m => m.Activo).Select(m => m.CodigoFuente).ToListAsync());
            void Municipios(params string[] numeros) => api.Fuente.Respuestas[llave] = () => new RespuestaFuente(
                [.. activos.Select(m => m == municipio ? new ResultadoParcial(m, ResultadoConsulta.ExitosaConDatos, [.. numeros.Select(n => Item(n))])
                    : new ResultadoParcial(m, ResultadoConsulta.ExitosaVacia, []))], 200, 10, null);
            Municipios("MU-1001", "MU-1002");
            api.Fuente.Respuestas[$"{canal}:{ConDigito(nit)}"] = NoRegistrado;

            var ciclo = await api.CicloAsync(canal);

            var logs = await api.EnDbAsync(db => db.LogMigracion.AsNoTracking().Where(l => l.CicloId == ciclo && l.TenantId == empresa).ToListAsync());
            logs.Select(l => l.MunicipioCodigo).Should().BeEquivalentTo(activos, "sin la fila suelta «sin municipio» que dejaba el error");
            logs.Should().OnlyContain(l => l.Resultado == ResultadoCiclo.Exitoso && l.MensajeError == null);
            api.Fuente.Llamadas[llave].Should().Be(1);
            api.Fuente.Llamadas[$"{canal}:{ConDigito(nit)}"].Should().Be(1, "siempre se consultan las dos formas");
            (await api.EnDbAsync(db => db.ConsultasFuente.Where(c => c.CicloId == ciclo && c.ClaveConsultada == ConDigito(nit)).Select(c => c.Resultado).ToListAsync()))
                .Should().HaveCount(activos.Count).And.OnlyContain(r => r == ResultadoConsulta.ExitosaVacia, "ni error ni correo de alerta");

            Municipios("MU-1002");
            await api.CicloAsync(canal);
            (await Comparendo(empresa, "MU1001"))!.Activo.Should().BeTrue();
            await api.CicloAsync(canal);
            (await Comparendo(empresa, "MU1001"))!.Activo.Should().BeFalse();
            (await Comparendo(empresa, "MU1002"))!.Activo.Should().BeTrue();
        }
        finally
        {
            await api.EnDbAsync(db => db.MunicipiosFuente.Where(m => m.CodigoFuente == municipio).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task HU15219_AC1_LoQueSoloTraeElNitConDigito_EntraYSigueActivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "901521922";
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        Responde(llave, "MU-1101");
        Responde($"{canal}:{ConDigito(nit)}", "MU-1102");

        for (var i = 0; i < 3; i++)
            (await Programado(canal, empresa)).Resultado.Should().Be(ResultadoCiclo.Exitoso);

        (await Comparendo(empresa, "MU1101"))!.Activo.Should().BeTrue();
        (await Comparendo(empresa, "MU1102"))!.Activo.Should().BeTrue("la fuente lo guarda con el dígito de verificación (caso Renting, 22/12/2026)");
        (await Foto(empresa, "MU1102")).AusenciasConsecutivas.Should().Be(0);
    }

    [Fact]
    public async Task HU15219_AC1_NingunaFormaDelNitRegistrada_EsSinComparendos_NoError()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "901521926";
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        api.Fuente.Respuestas[llave] = api.Fuente.Respuestas[$"{canal}:{ConDigito(nit)}"] = NoRegistrado;

        var ciclo = await api.CicloAsync(canal, empresa);

        var logs = await api.EnDbAsync(db => db.LogMigracion.AsNoTracking().Where(l => l.CicloId == ciclo && l.TenantId == empresa).ToListAsync());
        logs.Should().NotBeEmpty().And.OnlyContain(l => l.Resultado == ResultadoCiclo.Exitoso && l.MensajeError == null && l.CantidadObtenidas == 0);
        (await api.EnDbAsync(db => db.CiclosIngesta.SingleAsync(c => c.Id == ciclo))).Resultado.Should().Be(ResultadoCiclo.Exitoso);
    }

    [Fact]
    public async Task HU15219_AC1_NitQueDejaDeEstarRegistrado_CuentaComoSinComparendos_YPideDosConsultas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "901521925";
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        var activos = await api.EnDbAsync(db => db.MunicipiosFuente.Where(m => m.Activo).Select(m => m.CodigoFuente).ToListAsync());
        RespuestaFuente Trae(params string[] numeros) => activos.Count == 0 ? RespuestaFuente.Exitosa([.. numeros.Select(n => Item(n))])
            : new([.. activos.Select((m, i) => new ResultadoParcial(m, i == 0 && numeros.Length > 0 ? ResultadoConsulta.ExitosaConDatos : ResultadoConsulta.ExitosaVacia, i == 0 ? [.. numeros.Select(n => Item(n))] : []))], 200, 10, null);
        api.Fuente.Respuestas[llave] = () => Trae("MU-1401");
        api.Fuente.Respuestas[$"{canal}:{ConDigito(nit)}"] = () => Trae("MU-1402");
        await api.CicloAsync(canal);

        api.Fuente.Respuestas[$"{canal}:{ConDigito(nit)}"] = NoRegistrado;
        await api.CicloAsync(canal);
        (await Comparendo(empresa, "MU1402"))!.Activo.Should().BeTrue("una sola consulta no basta");
        await api.CicloAsync(canal);
        (await Comparendo(empresa, "MU1402"))!.Activo.Should().BeFalse();
        (await Comparendo(empresa, "MU1401"))!.Activo.Should().BeTrue();
    }

    [Fact]
    public async Task HU15219_AC1_FallaRealConElNitConDigito_EsError_YNoSumaAusencias()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "901521924";
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        Responde(llave, "MU-1301");
        await Programado(canal, empresa);

        Responde(llave);
        api.Fuente.Respuestas[$"{canal}:{ConDigito(nit)}"] = () => RespuestaFuente.Error(TipoErrorFuente.Red, "Fuente no disponible.");
        for (var i = 0; i < 3; i++)
        {
            var log = await Programado(canal, empresa);
            log.Resultado.Should().Be(ResultadoCiclo.Parcial);
            log.MensajeError.Should().NotBeNullOrEmpty();
        }

        (await Foto(empresa, "MU1301")).AusenciasConsecutivas.Should().Be(0);
        (await Comparendo(empresa, "MU1301"))!.Activo.Should().BeTrue();
    }

    [Theory]
    [InlineData(CanalIngesta.MunicipalNit, "901521902")]
    [InlineData(CanalIngesta.MunicipalPlaca, "MUN102")]
    public async Task HU15219_AC2_AC3_UnaAusenciaNoInactiva_DosSeguidasSi(CanalIngesta canal, string clave)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, llave) = await EmpresaMunicipal(canal, clave);
        Responde(llave, "MU-2001", "MU-2002");
        await Programado(canal, empresa);

        Responde(llave, "MU-2002");
        (await Programado(canal, empresa)).CantidadInactivadas.Should().Be(0);
        var foto = await Foto(empresa, "MU2001");
        (foto.Presente, foto.AusenteDesde, foto.AusenciasConsecutivas).Should().Be((true, (DateTimeOffset?)null, (short)1));
        (await Comparendo(empresa, "MU2001"))!.Activo.Should().BeTrue();

        (await Programado(canal, empresa)).CantidadInactivadas.Should().Be(1);
        foto = await Foto(empresa, "MU2001");
        foto.Presente.Should().BeFalse();
        foto.AusenteDesde.Should().NotBeNull("solo al pasar a ausente empieza a contar el «N de 3» del DP");
        var c = (await Comparendo(empresa, "MU2001"))!;
        (c.Activo, c.MotivoInactivacion).Should().Be((false, MotivoInactivacion.DesaparecidoFuente));
        (await Comparendo(empresa, "MU2002"))!.Activo.Should().BeTrue();
    }

    [Theory]
    [InlineData("901521903", true)]
    [InlineData("901521904", false)]
    public async Task HU15219_AC4_SiReaparece_ElConteoVuelveACero(string nit, bool programado)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        Responde(llave, "MU-3001");
        await Programado(canal, empresa);
        Responde(llave);
        await Programado(canal, empresa);
        (await Foto(empresa, "MU3001")).AusenciasConsecutivas.Should().Be(1);

        Responde(llave, "MU-3001");
        await (programado ? Programado(canal, empresa) : Manual(canal, empresa));
        (await Foto(empresa, "MU3001")).AusenciasConsecutivas.Should().Be(0);

        Responde(llave);
        await Programado(canal, empresa);
        (await Comparendo(empresa, "MU3001"))!.Activo.Should().BeTrue("las dos ausencias no son seguidas");
    }

    [Theory]
    [InlineData("901521905", "manual")]
    [InlineData("901521906", "error")]
    [InlineData("901521907", "referenciaProveedor")]
    public async Task HU15219_AC5_ManualErrorYReferenciaDeProveedor_NoSumanNiReinician(string nit, string caso)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, nit);
        Responde(llave, "MU-4001", "MU-4002");
        await Programado(canal, empresa);
        Responde(llave, "MU-4002");
        await Programado(canal, empresa);

        LogMigracion log;
        switch (caso)
        {
            case "manual":
                (await Manual(canal, empresa)).Resultado.Should().Be(ResultadoCiclo.Exitoso);
                log = await Manual(canal, empresa);
                break;
            case "error":
                api.Fuente.Respuestas[llave] = api.Fuente.Respuestas[$"{canal}:{ConDigito(nit)}"] = () => RespuestaFuente.Error(TipoErrorFuente.Red, "Fuente no disponible.");
                log = await Programado(canal, empresa);
                log.Resultado.Should().Be(ResultadoCiclo.Fallido);
                api.Fuente.Respuestas.TryRemove($"{canal}:{ConDigito(nit)}", out _);
                break;
            default:
                await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa && c.Canal == canal)
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevisionProveedor, Guid.NewGuid())));
                log = await Programado(canal, empresa);
                log.ConsultaDeReferenciaProveedor.Should().BeTrue();
                break;
        }

        log.CantidadInactivadas.Should().Be(0);
        var foto = await Foto(empresa, "MU4001");
        (foto.Presente, foto.AusenciasConsecutivas).Should().Be((true, (short)1));

        Responde(llave, "MU-4002");
        (await Programado(canal, empresa)).CantidadInactivadas.Should().Be(1, "la siguiente programada completa es la segunda ausencia");
    }

    private static readonly string[] Cinco = ["MU-5001", "MU-5002", "MU-5003", "MU-5004", "MU-5005"];

    /// <param name="llegaOtro">Que en las consultas sin los cinco llegue un comparendo nuevo no prueba que la fuente los siga reportando.</param>
    [Theory]
    [InlineData(CanalIngesta.MunicipalNit, "901521908", false)]
    [InlineData(CanalIngesta.MunicipalNit, "901521909", true)]
    [InlineData(CanalIngesta.MunicipalPlaca, "MUN108", false)]
    public async Task HU15219_AC6_DesaparicionMasiva_LaPrimeraNoAbreRevision_LaSegundaSi_YAceptarLosInactiva(CanalIngesta canal, string clave, bool llegaOtro)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, llave) = await EmpresaMunicipal(canal, clave);
        Responde(llave, Cinco);
        await Programado(canal, empresa);
        var activos = llegaOtro ? 6 : 5;

        Responde(llave, llegaOtro ? ["MU-5900"] : []);
        var primera = await Programado(canal, empresa);
        primera.ComparendosEnRevisionPorAusencia.Should().BeNull("la primera consulta vacía no abre revisión");
        primera.DesaparicionMasivaPendiente.Should().BeTrue("tampoco sirve de evidencia para confirmar un DP");
        (await Activos(empresa)).Should().Be(activos);

        var segunda = await Programado(canal, empresa);
        segunda.ComparendosEnRevisionPorAusencia.Should().HaveCount(5);
        segunda.CantidadInactivadas.Should().Be(0);
        (await Programado(canal, empresa)).CantidadInactivadas.Should().Be(0, "esperan la aceptación");
        (await Activos(empresa)).Should().Be(activos);

        await AceptarAusencias(segunda.Id);
        var aplicada = await Manual(canal, empresa);
        aplicada.CantidadInactivadas.Should().Be(5);
        aplicada.DesaparicionMasivaPendiente.Should().BeFalse();
        (await Activos(empresa)).Should().Be(activos - 5);
    }

    [Fact]
    public async Task HU15219_AC6_SiVuelveUnoEnLaSegunda_NoHayRevisionYLosDemasQuedanAusentes()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521910");
        Responde(llave, [.. Cinco, "MU-5006"]);
        await Programado(canal, empresa);
        Responde(llave);
        await Programado(canal, empresa);

        Responde(llave, "MU-5006");
        var segunda = await Programado(canal, empresa);

        segunda.DesaparicionMasivaPendiente.Should().BeFalse();
        segunda.CantidadInactivadas.Should().Be(5);
        (await Comparendo(empresa, "MU5006"))!.Activo.Should().BeTrue();
    }

    [Fact]
    public async Task HU15219_AC6_PrimeraVacia_RetieneTambienAlQueYaLlevabaUnaAusencia()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521911");
        Responde(llave, Cinco);
        await Programado(canal, empresa);
        Responde(llave, Cinco[1..]);
        await Programado(canal, empresa);

        Responde(llave);
        var primeraVacia = await Programado(canal, empresa);
        primeraVacia.CantidadInactivadas.Should().Be(0, "si saliera uno, los otros cuatro quedarían bajo el umbral y se inactivarían sin revisión");
        primeraVacia.ComparendosEnRevisionPorAusencia.Should().BeNull();

        (await Programado(canal, empresa)).ComparendosEnRevisionPorAusencia.Should().HaveCount(5);
        (await Activos(empresa)).Should().Be(5);
    }

    [Fact]
    public async Task HU15219_RevisionAbiertaAntesDelDespliegue_SigueReteniendoYAlAceptarseSeAplica()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521912");
        Responde(llave, Cinco);
        var anterior = await Programado(canal, empresa);
        // Como la dejaba la versión anterior: revisión abierta y fotos sin conteo.
        await api.EnDbAsync(async db =>
        {
            var ids = await db.Comparendos.Where(c => c.TenantId == empresa).Select(c => c.Id).ToArrayAsync();
            await db.LogMigracion.Where(l => l.Id == anterior.Id).ExecuteUpdateAsync(u => u
                .SetProperty(l => l.DesaparicionMasivaPendiente, true).SetProperty(l => l.ComparendosEnRevisionPorAusencia, ids));
        });

        Responde(llave, "MU-5901");
        var retenida = await Manual(canal, empresa);
        (retenida.DesaparicionMasivaPendiente, retenida.CantidadInactivadas).Should().Be((true, 0));
        (await Foto(empresa, "MU5001")).AusenciasConsecutivas.Should().Be(0);

        await AceptarAusencias(anterior.Id);
        Responde(llave);
        var aplicada = await Programado(canal, empresa);
        aplicada.CantidadInactivadas.Should().Be(5, "lo aceptado por una persona no espera otra consulta");
        aplicada.ComparendosEnRevisionPorAusencia.Should().BeNull("el que llegó después lleva una sola ausencia");
        var otro = await Foto(empresa, "MU5901");
        (otro.Presente, otro.AusenciasConsecutivas).Should().Be((true, (short)1));
    }

    [Fact]
    public async Task HU15219_AplicarUnaRevisionAceptada_NoLiberaAOtroGrupoQueTambienFalta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521914");
        string[] otros = ["MU-5101", "MU-5102", "MU-5103", "MU-5104", "MU-5105"];
        Responde(llave, [.. Cinco, .. otros]);
        await Programado(canal, empresa);
        Responde(llave, otros);
        await Programado(canal, empresa);

        Responde(llave, "MU-5902");
        var apertura = await Programado(canal, empresa);
        apertura.ComparendosEnRevisionPorAusencia.Should().HaveCount(5, "el segundo grupo lleva una sola ausencia");
        await AceptarAusencias(apertura.Id);
        var aplicada = await Manual(canal, empresa);
        aplicada.CantidadInactivadas.Should().Be(5);
        aplicada.ComparendosEnRevisionPorAusencia.Should().BeNull();
        aplicada.DesaparicionMasivaPendiente.Should().BeTrue("faltan otros cinco sin revisar: no sirve de evidencia para un DP");

        var siguiente = await Programado(canal, empresa);
        siguiente.CantidadInactivadas.Should().Be(0);
        siguiente.ComparendosEnRevisionPorAusencia.Should().HaveCount(5);
        (await Activos(empresa)).Should().Be(6);
    }

    [Fact]
    public async Task HU15219_CambioDeProveedorEntreLasDosAusencias_NoEvitaLaRevision()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521915");
        Responde(llave, Cinco);
        await Programado(canal, empresa);
        Responde(llave, "MU-5903");
        await Programado(canal, empresa);

        await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa && c.Canal == canal)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevisionProveedor, Guid.NewGuid())));
        (await Programado(canal, empresa)).ConsultaDeReferenciaProveedor.Should().BeTrue();

        var segunda = await Programado(canal, empresa);
        segunda.CantidadInactivadas.Should().Be(0);
        segunda.ComparendosEnRevisionPorAusencia.Should().HaveCount(5);
        (await Activos(empresa)).Should().Be(6);
    }

    [Fact]
    public async Task HU15219_CadaMunicipioCuentaPorSuLado_YElQueFallaNoSuma()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521916");
        await api.EnDbAsync(async db =>
        {
            db.MunicipiosFuente.AddRange(
                new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = "PRB-UNO", Nombre = "Municipio uno", Activo = true },
                new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = "PRB-DOS", Nombre = "Municipio dos", Activo = true });
            await db.SaveChangesAsync();
        });
        api.Fuente.Respuestas[$"{canal}:{ConDigito("901521916")}"] = NoRegistrado;
        void Municipios(ResultadoParcial uno, ResultadoParcial dos) => api.Fuente.Respuestas[llave] = () => new RespuestaFuente([uno, dos], 200, 10, null);
        ResultadoParcial Vacio(string municipio) => new(municipio, ResultadoConsulta.ExitosaVacia, []);

        Municipios(new("PRB-UNO", ResultadoConsulta.ExitosaConDatos, [Item("MU-8001")]), new("PRB-DOS", ResultadoConsulta.ExitosaConDatos, [Item("MU-8002")]));
        await api.CicloAsync(canal);
        Municipios(Vacio("PRB-UNO"), new("PRB-DOS", ResultadoConsulta.Error, [], TipoErrorFuente.Red, "Sin conexión"));
        await api.CicloAsync(canal);
        ((await Foto(empresa, "MU8001")).AusenciasConsecutivas, (await Foto(empresa, "MU8002")).AusenciasConsecutivas).Should().Be(((short)1, (short)0));

        Municipios(Vacio("PRB-UNO"), Vacio("PRB-DOS"));
        await api.CicloAsync(canal);
        (await Comparendo(empresa, "MU8001"))!.Activo.Should().BeFalse();
        (await Comparendo(empresa, "MU8002"))!.Activo.Should().BeTrue("la consulta con error no contó");
    }

    [Fact]
    public async Task HU15219_DpEnviado_QuedaPorConfirmarSoloEnLaSegundaAusencia_YDesdeAhiCuenta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const CanalIngesta canal = CanalIngesta.MunicipalNit;
        var ct = TestContext.Current.CancellationToken;
        var (empresa, llave) = await EmpresaMunicipal(canal, "901521917");
        Responde(llave, "MU-9001");
        await Programado(canal, empresa);
        var id = (await Comparendo(empresa, "MU9001"))!.Id;
        await api.EnDbAsync(async db =>
        {
            db.DerechosPeticion.Add(new DerechoPeticion
            {
                Id = Guid.NewGuid(), TenantId = empresa, ComparendoId = id, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(),
                Radicado = $"DP-2026-{Random.Shared.Next(999999):D6}", OrganismoTransitoId = Guid.NewGuid(), DocumentoArchivoId = Guid.NewGuid(),
                EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Enviado, EnviadoPor = Guid.NewGuid(), CreadoEn = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        });
        Task<DerechoPeticion> Dp() => api.EnDbAsync(db => db.DerechosPeticion.AsNoTracking().SingleAsync(d => d.ComparendoId == id));

        var inicio = api.Reloj.Ahora;
        try
        {
            Responde(llave);
            api.Reloj.Ahora = inicio.AddHours(1);
            await Programado(canal, empresa);
            (await Dp()).Estado.Should().Be(EstadoDp.Enviado);

            api.Reloj.Ahora = inicio.AddHours(2);
            await Programado(canal, empresa);
            var dp = await Dp();
            dp.RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
            (await api.EnDbAsync(db => Flit.Comparendos.Api.Modulos.DerechosPeticion.ConfirmacionDp.ConsultasQueCuentanAsync(db, id, empresa, dp.RespuestaRegistradaEn!.Value, ct)))
                .Should().ContainSingle().Which.Cantidad.Should().Be(1, "la consulta de la primera ausencia no cuenta para el «N de 3»");
        }
        finally
        {
            api.Reloj.Ahora = inicio;
        }
    }

    [Fact]
    public async Task HU15219_AC7_Simit_SigueMarcandoAusenteALaPrimera()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string nit = "901521913";
        var empresa = await EmpresaConNit(nit);
        Responde($"SimitNit:{nit}", "MU-7001");
        await Programado(CanalIngesta.SimitNit, empresa);

        Responde($"SimitNit:{nit}");
        (await Programado(CanalIngesta.SimitNit, empresa)).CantidadInactivadas.Should().Be(1);

        var foto = await Foto(empresa, "MU7001");
        (foto.Presente, foto.AusenciasConsecutivas).Should().Be((false, (short)0));
    }
}

/// <summary>HU #13460 — el programador encola cada trabajo una sola vez por minuto aunque revisen dos réplicas.</summary>
public sealed class ProgramadorTests(ApiDePrueba api) : IClassFixture<ApiDePrueba>
{
    /// <summary>HU #13521: la agenda de cada empresa; solo la ACTIVA con el canal encendido, una vez por minuto.</summary>
    [Fact]
    public async Task DosRevisionesDelMismoMinuto_EncolanUnaSolaVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.Hoy(new DateOnly(2026, 10, 13));
        var hora = Flit.Comparendos.Domain.Tiempo.ColombiaTime.From(api.Reloj.Ahora).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var (activa, borrador, apagada) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await api.EnDbAsync(async db =>
        {
            await db.TrabajosProgramados.ExecuteUpdateAsync(u => u.SetProperty(t => t.Activo, false));
            foreach (var (t, estado, encendido) in new[] { (activa, EstadoConfiguracionConsultas.Activa, true), (borrador, EstadoConfiguracionConsultas.Borrador, true), (apagada, EstadoConfiguracionConsultas.Activa, false) })
            {
                db.ConfiguracionesConsultas.Add(new Flit.Comparendos.Api.Persistence.Modelo.ConfiguracionConsultas { TenantId = t, Estado = estado, CreadoEn = api.Reloj.Ahora });
                db.ConfiguracionConsultaCanales.Add(new Flit.Comparendos.Api.Persistence.Modelo.ConfiguracionConsultaCanal
                {
                    Id = Guid.NewGuid(), TenantId = t, Canal = CanalIngesta.SimitNit, Encendido = encendido, Proveedor = "simulado", Horas = [hora, "23:59"], CreadoEn = api.Reloj.Ahora,
                });
            }

            await db.SaveChangesAsync();
        });

        var cola = api.App.Services.GetRequiredService<Flit.Comparendos.Api.Modulos.Trabajos.ColaTrabajos>();
        var replica1 = ActivatorUtilities.CreateInstance<Flit.Comparendos.Api.Modulos.Trabajos.ProgramadorTrabajos>(api.App.Services);
        var replica2 = ActivatorUtilities.CreateInstance<Flit.Comparendos.Api.Modulos.Trabajos.ProgramadorTrabajos>(api.App.Services);
        await replica1.RevisarAsync(TestContext.Current.CancellationToken);
        await replica2.RevisarAsync(TestContext.Current.CancellationToken);

        using var corte = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var leidas = new List<Flit.Comparendos.Api.Modulos.Trabajos.SolicitudTrabajo>();
        try
        {
            await foreach (var s in cola.LeerAsync(corte.Token))
                leidas.Add(s);
        }
        catch (OperationCanceledException)
        {
        }

        var unica = leidas.Should().ContainSingle().Subject;
        (unica.Tipo, unica.TenantId).Should().Be((TipoTrabajo.IngestaSimitNit, (Guid?)activa));
    }
}
