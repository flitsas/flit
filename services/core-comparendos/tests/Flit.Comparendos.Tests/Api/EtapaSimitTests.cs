using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Fuente de prueba con la consulta de resoluciones (Frente 7): lo que responde cada documento y cada llamada recibida.</summary>
public sealed class ApiConResoluciones : ApiConFuente
{
    public ConcurrentDictionary<string, Func<RespuestaResoluciones>> Resoluciones { get; } = new();
    public ConcurrentQueue<(string Documento, string Proveedor, Guid Empresa)> Llamadas { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddSingleton<IFuenteComparendos>(new ConResoluciones(this));
    }

    private sealed class ConResoluciones(ApiConResoluciones api) : IFuenteComparendos
    {
        public Task<IReadOnlyList<ProveedorFuente>> ProveedoresAsync(CancellationToken ct) => api.Fuente.ProveedoresAsync(ct);

        public Task<RespuestaFuente> ConsultarAsync(ClaveConsulta clave, string proveedor, Guid empresa, CancellationToken ct) =>
            api.Fuente.ConsultarAsync(clave, proveedor, empresa, ct);

        public Task<RespuestaResoluciones> ConsultarResolucionesAsync(TipoDocumento tipoDocumento, string numeroDocumento, string proveedor, Guid empresa, CancellationToken ct)
        {
            api.Llamadas.Enqueue((numeroDocumento, proveedor, empresa));
            return Task.FromResult(api.Resoluciones.TryGetValue(numeroDocumento, out var r) ? r() : new RespuestaResoluciones([], null));
        }
    }
}

/// <summary>
/// Frente 7 (épica #15065), sesión S2: lista de origen, etapa en SIMIT y resoluciones. Hoy = viernes 9-oct-2026.
/// </summary>
public sealed class EtapaSimitTests(ApiConResoluciones api) : IClassFixture<ApiConResoluciones>
{
    private static ItemFuente Item(string numero, string? lista = null, string? estado = null, string? resolucion = null, DateOnly? fechaResolucion = null,
        string? coactivo = null, DateOnly? fechaCoactivo = null) => new()
    {
        Numero = numero, Placa = "ETP123", FechaImposicion = new DateOnly(2026, 8, 1), FechaNotificacion = new DateOnly(2026, 8, 10), ValorTotal = 500000m,
        ListaOrigen = lista, EstadoFuente = estado, NumeroResolucion = resolucion, FechaResolucion = fechaResolucion, NumeroCoactivo = coactivo, FechaCoactivo = fechaCoactivo,
    };

    private static string NitNuevo() => $"9{Random.Shared.Next(10000000, 99999999)}";

    private async Task<(Guid Empresa, string Nit)> EmpresaConNitAsync(bool consultarResoluciones = false)
    {
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        if (consultarResoluciones)
        {
            var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
            (await super.PutAsJsonAsync($"/api/v1/comparendos/admin/empresas/{empresa}/capacidades", new
            {
                hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false,
                tipoIntegracionConductor = "Manual", requiereRepresentanteLegal = true, consultarResoluciones = true,
            })).EnsureSuccessStatusCode();
        }

        var nit = NitNuevo();
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar])).PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }))
            .EnsureSuccessStatusCode();
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        return (empresa, nit);
    }

    private Task<Comparendo> Comparendo(Guid empresa, string normalizado) =>
        api.EnDbAsync(db => db.Comparendos.AsNoTracking().SingleAsync(c => c.TenantId == empresa && c.NumeroNormalizado == normalizado));

    // ── Reglas puras (contrato §2.1) ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(CanalIngesta.SimitNit, false, null, false, EtapaSimit.Comparendo)]
    [InlineData(CanalIngesta.SimitNit, true, null, false, EtapaSimit.Multa)]
    [InlineData(CanalIngesta.SimitPlaca, false, ListaSimit.Multas, false, EtapaSimit.Comparendo)]
    [InlineData(CanalIngesta.SimitNit, false, ListaSimit.Comparendos, false, EtapaSimit.Comparendo)]
    [InlineData(CanalIngesta.SimitNit, true, ListaSimit.Multas, true, EtapaSimit.CobroCoactivo)]
    [InlineData(CanalIngesta.SimitNit, false, null, true, EtapaSimit.CobroCoactivo)]
    public void Calcular_MultaSoloConPrueba_CoactivoSiLaFuenteLoDice(CanalIngesta canal, bool conResolucion, ListaSimit? lista, bool coactivo, EtapaSimit esperada)
    {
        var c = new Comparendo { FuentePrincipal = canal, ListaSimit = lista, EnCobroCoactivo = coactivo, EstadoFuente = "Pendiente de pago" };
        EtapaSimitCalculo.Calcular(c, conResolucion, new HashSet<string>()).Should().Be(esperada, "«Pendiente de pago» no cuenta como multa mientras la configuración esté vacía");
    }

    [Theory]
    [InlineData(CanalIngesta.MunicipalNit)]
    [InlineData(CanalIngesta.MunicipalPlaca)]
    [InlineData(null)]
    public void Calcular_MunicipalYOcr_NoTienenEtapa(CanalIngesta? canal)
    {
        var c = new Comparendo { FuentePrincipal = canal, EnCobroCoactivo = true };
        EtapaSimitCalculo.Calcular(c, true, new HashSet<string>()).Should().BeNull();
    }

    [Fact]
    public void Calcular_EstadoDeLaConfiguracion_CuentaComoMulta_SinImportarMayusculasNiTildes()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Comparendos:EtapaSimit:EstadosFuenteQueSonMulta:0"] = "Pendiente de Pago",
        }).Build();
        var estados = EtapaSimitCalculo.EstadosConfigurados(config);
        var c = new Comparendo { FuentePrincipal = CanalIngesta.SimitNit, EstadoFuente = "PENDIENTE DE PAGO" };

        EtapaSimitCalculo.Calcular(c, false, estados).Should().Be(EtapaSimit.Multa);
        EtapaSimitCalculo.Calcular(new Comparendo { FuentePrincipal = CanalIngesta.SimitNit, EstadoFuente = "Pendiente" }, false, estados).Should().Be(EtapaSimit.Comparendo);
        EtapaSimitCalculo.EstadosConfigurados(new ConfigurationBuilder().Build()).Should().BeEmpty("vacía por defecto");
    }

    [Fact]
    public void Combinar_LaListaNoRetrocede()
    {
        EtapaSimitCalculo.Combinar(ListaSimit.Multas, ListaSimit.Comparendos).Should().Be(ListaSimit.Multas);
        EtapaSimitCalculo.Combinar(ListaSimit.Comparendos, ListaSimit.Multas).Should().Be(ListaSimit.Multas);
        EtapaSimitCalculo.Combinar(null, ListaSimit.Comparendos).Should().Be(ListaSimit.Comparendos);
        EtapaSimitCalculo.Combinar(ListaSimit.Multas, null).Should().Be(ListaSimit.Multas, "una fuente sin lista no borra lo que ya se sabe");
        EtapaSimitCalculo.Lista("Multas").Should().Be(ListaSimit.Multas);
        EtapaSimitCalculo.Lista("otra").Should().BeNull();
    }

    // ── Ingesta ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Etapa_ListaMultasSinNumeroDeResolucion_EsComparendo_YConResolucionEsMulta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0005", "multas", "Pendiente"), Item("E-0006", "multas", "Pendiente", "9005", new DateOnly(2026, 8, 7))]);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await Comparendo(empresa, "E0005")).EtapaSimit.Should().Be(EtapaSimit.Comparendo);
        (await Comparendo(empresa, "E0006")).EtapaSimit.Should().Be(EtapaSimit.Multa);
    }

    [Fact]
    public async Task Ingesta_GuardaLaLista_YCalculaLaEtapaDeCadaFila()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
            [Item("E-0001", "multas"), Item("E-0002", "comparendos"), Item("E-0003")]);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var multa = await Comparendo(empresa, "E0001");
        (multa.ListaSimit, multa.EtapaSimit).Should().Be((ListaSimit.Multas, EtapaSimit.Comparendo), "la lista «multas» sin número de resolución no es prueba de multa");
        multa.EtapaSimitCambiadaEn.Should().BeNull("el primer cálculo no es un cambio de estado");
        var comparendo = await Comparendo(empresa, "E0002");
        (comparendo.ListaSimit, comparendo.EtapaSimit).Should().Be((ListaSimit.Comparendos, EtapaSimit.Comparendo));
        var sinLista = await Comparendo(empresa, "E0003");
        (sinLista.ListaSimit, sinLista.EtapaSimit).Should().Be((null, EtapaSimit.Comparendo), "SmartCloud no distingue la lista y sin prueba de resolución sigue siendo comparendo");
    }

    [Fact]
    public async Task Ingesta_UnNumeroEsUnComparendo_PasaDeListaComparendosAMultas_SinDuplicar_YNoRetrocede()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0010", "comparendos")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, "E0010")).EtapaSimit.Should().Be(EtapaSimit.Comparendo);

        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0010", "multas")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa && c.NumeroNormalizado == "E0010"))).Should().Be(1);
        var c = await Comparendo(empresa, "E0010");
        (c.ListaSimit, c.EtapaSimit).Should().Be((ListaSimit.Multas, EtapaSimit.Comparendo), "pasar de lista no cambia la etapa sin resolución");

        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0010", "comparendos")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, "E0010")).ListaSimit.Should().Be(ListaSimit.Multas, "una respuesta posterior con otra lista no baja la etapa");
    }

    [Fact]
    public async Task LineaDeTiempo_ResolucionSancionatoria_LlevaElNumeroYLaFechaDeLaFuente_UnaSolaVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0020", "multas", resolucion: "9485", fechaResolucion: new DateOnly(2026, 8, 7))]);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var c = await Comparendo(empresa, "E0020");
        var eventos = await api.EnDbAsync(db => db.Timeline.AsNoTracking().Where(t => t.ComparendoId == c.Id && t.Tipo == TipoEventoTimeline.ResolucionSancionatoria).ToListAsync());
        var e = eventos.Should().ContainSingle("el evento se registra al cambiar de etapa, no en cada ciclo").Subject;
        e.Descripcion.Should().Be("Resolución sancionatoria 9485");
        DateOnly.FromDateTime(e.OcurridoEn.ToOffset(TimeSpan.FromHours(-5)).DateTime).Should().Be(new DateOnly(2026, 8, 7));
    }

    [Fact]
    public async Task LineaDeTiempo_CobroCoactivo_LlevaElNumeroYLaFechaDeLaFuente_AlIngresarYAlCambiar()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
        [
            Item("E-0030", "multas", "Cobro coactivo", "9500", new DateOnly(2026, 7, 1), "C-77", new DateOnly(2026, 9, 1)),
            Item("E-0031", "multas", "Pendiente", "9501", new DateOnly(2026, 7, 1)),
        ]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var nuevo = await Comparendo(empresa, "E0030");
        nuevo.EtapaSimit.Should().Be(EtapaSimit.CobroCoactivo);
        var evento = (await api.EnDbAsync(db => db.Timeline.AsNoTracking().Where(t => t.ComparendoId == nuevo.Id && t.Tipo == TipoEventoTimeline.CobroCoactivoDetectado).ToListAsync()))
            .Should().ContainSingle().Subject;
        evento.Descripcion.Should().Be("Cobro coactivo C-77");
        DateOnly.FromDateTime(evento.OcurridoEn.ToOffset(TimeSpan.FromHours(-5)).DateTime).Should().Be(new DateOnly(2026, 9, 1));

        // El que ya era multa pasa a coactivo en otro ciclo: cambia la etapa y queda su evento con la fecha de la fuente.
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
            [Item("E-0031", "multas", "Cobro coactivo", "9501", new DateOnly(2026, 7, 1), "C-78", new DateOnly(2026, 10, 1))]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var cambiado = await Comparendo(empresa, "E0031");
        cambiado.EtapaSimit.Should().Be(EtapaSimit.CobroCoactivo);
        (await api.EnDbAsync(db => db.Timeline.AsNoTracking().SingleAsync(t => t.ComparendoId == cambiado.Id && t.Tipo == TipoEventoTimeline.CobroCoactivoDetectado)))
            .Descripcion.Should().Be("Cobro coactivo C-78");
    }

    [Fact]
    public async Task Etapa_UnCambioRealDeEtapa_SiSellaLaFechaDeCambio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0050", "multas")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, "E0050")).EtapaSimitCambiadaEn.Should().BeNull();

        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0050", "multas", resolucion: "9050", fechaResolucion: new DateOnly(2026, 8, 7))]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var c = await Comparendo(empresa, "E0050");
        c.EtapaSimit.Should().Be(EtapaSimit.Multa);
        c.EtapaSimitCambiadaEn.Should().NotBeNull("de Comparendo a Multa sí es un cambio de estado");
    }

    [Fact]
    public async Task LineaDeTiempo_ResolucionSancionatoria_NoSeDuplicaAlPasarDeCoactivoAMulta_YSeRegistraAlEntrarEnCoactivoConResolucion()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        // Entra ya en coactivo y con resolución: el evento de la resolución también queda (antes se perdía).
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
            [Item("E-0060", "multas", "Cobro coactivo", "9060", new DateOnly(2026, 7, 1), "C-60", new DateOnly(2026, 9, 1))]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var c = await Comparendo(empresa, "E0060");
        c.EtapaSimit.Should().Be(EtapaSimit.CobroCoactivo);
        async Task<int> Resoluciones() => await api.EnDbAsync(db => db.Timeline.CountAsync(t => t.ComparendoId == c.Id && t.Tipo == TipoEventoTimeline.ResolucionSancionatoria));
        (await Resoluciones()).Should().Be(1);

        // Sale del coactivo y vuelve a multa: la misma resolución no se registra otra vez.
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0060", "multas", "Pendiente", "9060", new DateOnly(2026, 7, 1), "C-60", new DateOnly(2026, 9, 1)) with { EstadoCartera = "Pendiente" }]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Comparendo(empresa, "E0060")).EtapaSimit.Should().Be(EtapaSimit.Multa);
        (await Resoluciones()).Should().Be(1, "un solo evento por número de resolución");

        // Otra resolución distinta sí es otro evento.
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0060", "multas", "Pendiente", "9061", new DateOnly(2026, 9, 5)) with { EstadoCartera = "Pendiente" }]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await Resoluciones()).Should().Be(2);
    }

    [Fact]
    public async Task Etapa_DeLosComparendosQueYaExisten_SeCalculaEnElSiguienteCiclo_AunqueLaFuenteNoCambie()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("E-0040", "multas", resolucion: "9600", fechaResolucion: new DateOnly(2026, 8, 7)), Item("E-0041")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        // Como estaban antes del Frente 7: sin lista ni etapa.
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.EtapaSimit, (EtapaSimit?)null).SetProperty(c => c.EtapaSimitCambiadaEn, (DateTimeOffset?)null).SetProperty(c => c.ListaSimit, (ListaSimit?)null)));

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var multa = await Comparendo(empresa, "E0040");
        multa.EtapaSimit.Should().Be(EtapaSimit.Multa, "el número de resolución guardado basta aunque ya no llegue el campo nuevo");
        multa.EtapaSimitCambiadaEn.Should().BeNull("el primer cálculo de lo que ya existía no es un cambio de estado: el reporte por correo no debe mandar miles de filas");
        var comparendo = await Comparendo(empresa, "E0041");
        comparendo.EtapaSimit.Should().Be(EtapaSimit.Comparendo);
        comparendo.EtapaSimitCambiadaEn.Should().BeNull();
        (await api.EnDbAsync(db => db.Timeline.CountAsync(t => t.ComparendoId == multa.Id && t.Tipo == TipoEventoTimeline.ResolucionSancionatoria)))
            .Should().Be(1, "el evento ya estaba registrado por el primer ciclo: no se repite al recalcular");
    }

    // ── Consulta de resoluciones ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Resoluciones_SeUnenAlComparendoPorNumero_GuardanOrigen_YPonenLaEtapaEnMulta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync(consultarResoluciones: true);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("R-0100")]);
        api.Resoluciones[nit] = () => new RespuestaResoluciones(
        [
            new ResolucionFuente("7001", new DateOnly(2026, 8, 20), "r0100", new DateOnly(2026, 7, 1), "Pendiente", "BOGOTA", true, 800000m, "PEDRO PEREZ"),
            new ResolucionFuente("7002", new DateOnly(2026, 8, 21), "X-9999", null, null, null, null, 1000m, null),
        ], null);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var c = await Comparendo(empresa, "R0100");
        c.EtapaSimit.Should().Be(EtapaSimit.Multa, "la consulta de resoluciones confirma la resolución aunque la fuente principal no la traiga");
        var filas = await api.EnDbAsync(db => db.Resoluciones.AsNoTracking().Where(r => r.TenantId == empresa).OrderBy(r => r.Numero).ToListAsync());
        filas.Should().HaveCount(2);
        (filas[0].Origen, filas[0].ComparendoId, filas[0].Fotodeteccion, filas[0].NombreInfractor, filas[0].FechaComparendo, filas[0].ValorTotal)
            .Should().Be(("resoluciones", c.Id, true, "PEDRO PEREZ", new DateOnly(2026, 7, 1), 800000m));
        filas[1].ComparendoId.Should().BeNull("sin comparendo se guarda igual");
        api.Llamadas.Should().ContainSingle(l => l.Documento == nit && l.Empresa == empresa);

        var evento = await api.EnDbAsync(db => db.Timeline.AsNoTracking().SingleAsync(t => t.ComparendoId == c.Id && t.Tipo == TipoEventoTimeline.ResolucionSancionatoria));
        evento.Descripcion.Should().Be("Resolución sancionatoria 7001");

        // Otro ciclo no duplica las filas.
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        (await api.EnDbAsync(db => db.Resoluciones.CountAsync(r => r.TenantId == empresa))).Should().Be(2);
    }

    [Fact]
    public async Task Resoluciones_LaMismaQueTraeSimit_NoSeDuplica_YConservaSuOrigen()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync(consultarResoluciones: true);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("R-0110", "multas", resolucion: "7100", fechaResolucion: new DateOnly(2026, 8, 7))]);
        api.Resoluciones[nit] = () => new RespuestaResoluciones([new ResolucionFuente("7100", null, "R-0110", null, "Cobro coactivo", null, true, null, null)], null);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var fila = (await api.EnDbAsync(db => db.Resoluciones.AsNoTracking().Where(r => r.TenantId == empresa).ToListAsync())).Should().ContainSingle().Subject;
        (fila.Origen, fila.Fotodeteccion, fila.FechaResolucion).Should().Be(("simit", true, new DateOnly(2026, 8, 7)), "completa sin pisar lo que ya tenía");
    }

    [Fact]
    public async Task Resoluciones_EmpresaConLaConsultaApagada_NoLlama()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("R-0120")]);
        api.Resoluciones[nit] = () => new RespuestaResoluciones([new ResolucionFuente("7200", null, "R-0120", null, null, null, null, null, null)], null);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        api.Llamadas.Should().NotContain(l => l.Empresa == empresa);
        (await api.EnDbAsync(db => db.Resoluciones.CountAsync(r => r.TenantId == empresa))).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // HttpClient avisa que venció su plazo con una cancelación
    public async Task Resoluciones_SiLaConsultaFalla_ElCicloSigueConLosComparendos(bool seDemora)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync(consultarResoluciones: true);
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item("R-0130")]);
        api.Resoluciones[nit] = () => seDemora ? throw new TaskCanceledException("HttpClient.Timeout") : RespuestaResoluciones.Error("Verifik no respondió.");

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await Comparendo(empresa, "R0130")).EtapaSimit.Should().Be(EtapaSimit.Comparendo, "sin respuesta no se asume nada");
        (await api.EnDbAsync(db => db.Resoluciones.CountAsync(r => r.TenantId == empresa))).Should().Be(0);
    }

    // ── API para las pantallas (contrato §3) ─────────────────────────────────────────────────────

    [Fact]
    public async Task Bandeja_TraeEtapaListaYResolucion_ElFiltroPorEtapa_YElDetalleSusResoluciones()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
        [
            Item("B-0001", "multas", resolucion: "8001", fechaResolucion: new DateOnly(2026, 8, 7)), Item("B-0002", "comparendos"),
            Item("B-0003", "multas", "Cobro coactivo", "8003", new DateOnly(2026, 8, 7), "C-1", new DateOnly(2026, 9, 1)),
        ]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.BandejaExportar]));

        async Task<List<JsonElement>> Filas(string query) =>
            (await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos?{query}", TestContext.Current.CancellationToken)).GetProperty("items").EnumerateArray().ToList();

        var todas = await Filas(string.Empty);
        var multa = todas.Single(f => f.GetProperty("numero").GetString() == "B-0001");
        (multa.GetProperty("etapaSimit").GetString(), multa.GetProperty("listaSimit").GetString(), multa.GetProperty("numeroResolucion").GetString())
            .Should().Be(("Multa", "Multas", "8001"));
        todas.Single(f => f.GetProperty("numero").GetString() == "B-0002").GetProperty("numeroResolucion").ValueKind.Should().Be(JsonValueKind.Null);
        multa.GetProperty("fechaCaducidad").ValueKind.Should().Be(JsonValueKind.String);
        multa.GetProperty("fechaPrescripcion").ValueKind.Should().Be(JsonValueKind.String);

        (await Filas("etapaSimit=Multa")).Select(f => f.GetProperty("numero").GetString()).Should().Equal("B-0001");
        (await Filas("etapaSimit=Multa&etapaSimit=CobroCoactivo")).Should().HaveCount(2);
        (await Filas("etapaSimit=Multa,Comparendo")).Should().HaveCount(2);
        (await Filas("etapaSimit=Inventada")).Should().BeEmpty("un valor desconocido no deja pasar todo");

        var id = multa.GetProperty("id").GetGuid();
        var detalle = await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos/{id}", TestContext.Current.CancellationToken);
        (detalle.GetProperty("etapaSimit").GetString(), detalle.GetProperty("listaSimit").GetString(), detalle.GetProperty("numeroResolucion").GetString())
            .Should().Be(("Multa", "Multas", "8001"));
        var res = detalle.GetProperty("resoluciones").EnumerateArray().Should().ContainSingle().Subject;
        (res.GetProperty("numero").GetString(), res.GetProperty("origen").GetString()).Should().Be(("8001", "simit"));
    }

    [Fact]
    public async Task Bandeja_FiltroYContadoresPorVentanaDeDescuento_SonCoherentesConLaColumna()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (empresa, nit) = await EmpresaConNitAsync();
        static ItemFuente Con(string n, DateOnly? notificacion) => new() { Numero = n, Placa = "VEN123", FechaNotificacion = notificacion, ValorTotal = 1000m };
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa(
        [
            Con("V-0001", new DateOnly(2026, 10, 1)), Con("V-0002", new DateOnly(2026, 9, 25)), Con("V-0003", new DateOnly(2026, 8, 1)), Con("V-0004", new DateOnly(2026, 5, 1)), Con("V-0005", null),
        ]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.BandejaExportar]));
        var filas = (await cliente.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/comparendos", TestContext.Current.CancellationToken)).GetProperty("items").EnumerateArray()
            .Select(f => (Numero: f.GetProperty("numero").GetString()!, Ventana: f.GetProperty("ventanaDescuento").GetString()!)).ToList();
        filas.Select(f => f.Ventana).Distinct().Should().HaveCountGreaterThan(2, "el conjunto cubre varias ventanas");

        var contadores = await cliente.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/comparendos/contadores", TestContext.Current.CancellationToken);
        var ventanas = contadores.GetProperty("ventanasDescuento");
        foreach (var v in new[] { "Descuento50", "Descuento25", "SinDescuento", "SinFechaBase" })
        {
            var esperadas = filas.Where(f => f.Ventana == v).Select(f => f.Numero).Order().ToList();
            ventanas.GetProperty(v).GetInt32().Should().Be(esperadas.Count, $"contador {v}");
            var filtradas = (await cliente.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/comparendos?ventanaDescuento={v}", TestContext.Current.CancellationToken))
                .GetProperty("items").EnumerateArray().Select(f => f.GetProperty("numero").GetString()!).Order().ToList();
            filtradas.Should().Equal(esperadas, $"filtro {v}");
        }

        var dos = await cliente.GetFromJsonAsync<JsonElement>("/api/v1/comparendos/comparendos?ventanaDescuento=Descuento50,SinFechaBase", TestContext.Current.CancellationToken);
        dos.GetProperty("total").GetInt32().Should().Be(filas.Count(f => f.Ventana is "Descuento50" or "SinFechaBase"));
        (await cliente.GetAsync("/api/v1/comparendos/comparendos/excel?ventanaDescuento=SinFechaBase&columnas=numero,plazoLegal,etapaSimit", TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Configuracion_ConsultarResoluciones_SeLeeYSeEscribe_YAusenteNoLaCambia()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        object Pedido(bool? consultar) => consultar is null
            ? new { hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false, tipoIntegracionConductor = "Manual", requiereRepresentanteLegal = true }
            : new { hasRightPetitionModule = false, allowsContravenerConsultation = false, allowsContravenerChange = false, hasOcrAccess = false, hasReportesModule = false, tipoIntegracionConductor = "Manual", requiereRepresentanteLegal = true, consultarResoluciones = consultar.Value };
        var url = $"/api/v1/comparendos/admin/empresas/{empresa}/capacidades";

        (await super.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/admin/empresas/{empresa}/configuracion", TestContext.Current.CancellationToken))
            .GetProperty("consultarResoluciones").GetBoolean().Should().BeFalse();
        var r = await super.PutAsJsonAsync(url, Pedido(true), TestContext.Current.CancellationToken);
        r.EnsureSuccessStatusCode();
        (await r.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("consultarResoluciones").GetBoolean().Should().BeTrue();

        var sinCampo = await super.PutAsJsonAsync(url, Pedido(null), TestContext.Current.CancellationToken);
        sinCampo.EnsureSuccessStatusCode();
        (await super.GetFromJsonAsync<JsonElement>($"/api/v1/comparendos/admin/empresas/{empresa}/configuracion", TestContext.Current.CancellationToken))
            .GetProperty("consultarResoluciones").GetBoolean().Should().BeTrue("una pantalla que no envía el campo no lo apaga");
    }
}
