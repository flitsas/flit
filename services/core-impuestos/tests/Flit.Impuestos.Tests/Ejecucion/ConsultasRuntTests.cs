using System.Net;
using System.Text;
using Flit.Impuestos.Api;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.ApiLiquidacion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using M = Flit.Impuestos.Tests.Liquidaciones.EntornoMasiva;

namespace Flit.Impuestos.Tests.Ejecucion;

/// <summary>
/// ADR-0098 — cada consulta al RUNT con resultado se guarda cifrada en <c>impuestos.consultas_runt</c> y se reutiliza dentro del
/// mismo día calendario en <c>America/Bogota</c>, por compañía y placa, para cualquier liquidación. Desde las 00:00 de Colombia se
/// consulta de nuevo. <c>NoEncontrado</c> y <c>Transitorio</c> no se guardan; una fila ilegible manda al RUNT. Relanzar un ítem en
/// <c>DATOS_INCOMPLETOS</c> fuerza una consulta nueva; relanzar otro estado reutiliza la del día. Ni los bytes guardados ni el
/// <c>ToString</c> ni los logs llevan los datos.
/// </summary>
/// <example>
/// <code>
/// var r = await repositorio.ObtenerAsync(empresa, "ANT001", forzarConsulta: false, ct);
/// // r.Reutilizada == true si ya había una consulta de hoy en Colombia
/// </code>
/// </example>
public sealed class ConsultasRuntTests
{
    private static readonly string[] Gestor = [Permisos.LiquidacionesVer, Permisos.LiquidacionesCrear];

    [Fact]
    public async Task Dos_liquidaciones_distintas_el_mismo_dia_consultan_el_RUNT_una_vez()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba();
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt, configurar: DosPorDepartamento);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        var primero = await LiquidarAsync(api, empresa, "ANT001", ct);
        var segundo = await LiquidarAsync(api, empresa, "ANT001", ct);

        runt.Llamadas.Should().ContainSingle();
        (await ConsultasAsync(api, empresa, ct)).Should().ContainSingle();
        primero.ConsultaRuntId.Should().NotBeNull();
        segundo.ConsultaRuntId.Should().Be(primero.ConsultaRuntId, "el segundo ítem enlaza la misma consulta del día");
        segundo.Estado.Should().Be(EstadoItem.Enviado);
    }

    [Fact]
    public async Task Despues_de_la_medianoche_de_Bogota_consulta_de_nuevo_y_guarda_otra_fila()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba();
        // 2026-12-01 23:59 en Bogotá = 2026-12-02 04:59 UTC.
        var reloj = new RelojDePrueba { Ahora = new DateTimeOffset(2026, 12, 2, 4, 59, 0, TimeSpan.Zero) };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt, reloj);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        await LiquidarAsync(api, empresa, "ANT001", ct);
        reloj.Avanzar(TimeSpan.FromMinutes(2));
        await LiquidarAsync(api, empresa, "ANT001", ct);

        runt.Llamadas.Should().HaveCount(2, "a las 00:01 de Colombia ya no hay consulta del día");
        var filas = await ConsultasAsync(api, empresa, ct);
        filas.Should().HaveCount(2, "las filas anteriores no se borran");
        filas.Select(f => f.DiaConsulta).Should().BeEquivalentTo([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2)]);
    }

    [Fact]
    public async Task De_las_19_a_las_23_59_de_Bogota_sigue_siendo_el_mismo_dia_aunque_en_UTC_ya_sea_el_siguiente()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba();
        // 19:30 de Bogotá del 1 de diciembre = 00:30 UTC del 2.
        var reloj = new RelojDePrueba { Ahora = new DateTimeOffset(2026, 12, 2, 0, 30, 0, TimeSpan.Zero) };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt, reloj);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        await LiquidarAsync(api, empresa, "ANT001", ct);
        reloj.Ahora = new DateTimeOffset(2026, 12, 2, 4, 30, 0, TimeSpan.Zero); // 23:30 de Bogotá del 1.
        await LiquidarAsync(api, empresa, "ANT001", ct);

        runt.Llamadas.Should().ContainSingle();
        (await ConsultasAsync(api, empresa, ct)).Should().ContainSingle().Which.DiaConsulta.Should().Be(new DateOnly(2026, 12, 1));
        RepositorioConsultasRunt.DiaEnColombia(new DateTimeOffset(2026, 12, 2, 4, 59, 59, TimeSpan.Zero)).Should().Be(new DateOnly(2026, 12, 1));
        RepositorioConsultasRunt.DiaEnColombia(new DateTimeOffset(2026, 12, 2, 5, 0, 0, TimeSpan.Zero)).Should().Be(new DateOnly(2026, 12, 2));
    }

    [Fact]
    public async Task Otra_compania_no_reutiliza_la_consulta()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba();
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, a, ct);
        await EntornoEjecucion.SembrarEmpresaAsync(api, b, ct);

        var itemA = await LiquidarAsync(api, a, "ANT001", ct);
        var itemB = await LiquidarAsync(api, b, "ANT001", ct);

        runt.Llamadas.Select(l => l.Empresa).Should().Equal(a, b);
        (await ConsultasAsync(api, a, ct)).Should().ContainSingle().Which.Id.Should().Be(itemA.ConsultaRuntId!.Value);
        (await ConsultasAsync(api, b, ct)).Should().ContainSingle().Which.Id.Should().Be(itemB.ConsultaRuntId!.Value);
        itemB.ConsultaRuntId.Should().NotBe(itemA.ConsultaRuntId!.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_encontrado_y_transitorio_no_se_guardan(bool transitorio)
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba
        {
            Responder = _ => transitorio ? new ConsultaRunt.Transitorio("prueba") : new ConsultaRunt.NoEncontrado(),
        };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        var uno = await ObtenerAsync(api, empresa, "ANT001", false, ct);
        var dos = await ObtenerAsync(api, empresa, "ANT001", false, ct);

        uno.ConsultaRuntId.Should().BeNull();
        dos.Reutilizada.Should().BeFalse();
        runt.Llamadas.Should().HaveCount(2, "sin fila del día cada vez se consulta");
        (await ConsultasAsync(api, empresa, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Una_fila_del_dia_ilegible_manda_al_RUNT_y_avisa_sin_datos()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba();
        var logs = new RegistroDeLogs();
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt, logs: logs);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var ahora = DateTimeOffset.UtcNow;
        var ilegible = new ConsultaRuntGuardada
        {
            TenantId = empresa,
            Placa = "ANT001",
            ConsultadoEn = ahora,
            DiaConsulta = RepositorioConsultasRunt.DiaEnColombia(ahora),
            DatosCifrado = Encoding.UTF8.GetBytes("no es un cifrado"),
        };
        await using (var db = api.Contexto(empresa))
        {
            db.Add(ilegible);
            await db.SaveChangesAsync(ct);
        }

        var r = await ObtenerAsync(api, empresa, "ANT001", false, ct);

        runt.Llamadas.Should().ContainSingle();
        r.Reutilizada.Should().BeFalse();
        r.Consulta.Should().BeOfType<ConsultaRunt.Encontrado>();
        r.ConsultaRuntId.Should().NotBeNull().And.NotBe(ilegible.Id);
        (await ConsultasAsync(api, empresa, ct)).Should().HaveCount(2);
        logs.Todo.Should().Contain(ilegible.Id.ToString(), "el aviso identifica la fila por su id");
        logs.Todo.Should().NotContain("ANT001");
    }

    [Fact]
    public async Task Los_bytes_guardados_no_llevan_el_correo_en_claro_y_el_ToString_no_imprime_datos()
    {
        var ct = TestContext.Current.CancellationToken;
        var datos = RuntDePrueba.Antioquia();
        var runt = new RuntDePrueba();
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        await ObtenerAsync(api, empresa, "ANT001", false, ct);
        var reusada = await ObtenerAsync(api, empresa, "ANT001", false, ct);

        var fila = (await ConsultasAsync(api, empresa, ct)).Should().ContainSingle().Subject;
        fila.Formato.Should().Be(ConsultaRuntGuardada.FormatoActual);
        foreach (var texto in new[] { Encoding.UTF8.GetString(fila.DatosCifrado), Encoding.Latin1.GetString(fila.DatosCifrado) })
            texto.Should().NotContain(datos.Correo!).And.NotContain(datos.Telefono!).And.NotContain(datos.Direccion!).And.NotContain(datos.NumeroDocumento!);
        reusada.Reutilizada.Should().BeTrue();
        reusada.Consulta.Should().BeOfType<ConsultaRunt.Encontrado>().Which.Datos.Should().Be(datos, "descifra lo mismo que dio el RUNT");

        var guardados = DatosRuntGuardados.De(datos);
        guardados.Formato.Should().Be(1);
        guardados.ADatosRunt().Should().Be(datos);
        var impreso = guardados.ToString();
        impreso.Should().NotContain(datos.Correo!).And.NotContain(datos.Telefono!).And.NotContain(datos.Direccion!)
            .And.NotContain(datos.NumeroDocumento!).And.NotContain(datos.NombrePropietario!);
    }

    [Fact]
    public async Task El_log_del_reuso_lleva_solo_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        var datos = RuntDePrueba.Antioquia();
        var runt = new RuntDePrueba();
        var logs = new RegistroDeLogs();
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt, logs: logs);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        await LiquidarAsync(api, empresa, "ANT001", ct);
        var segundo = await LiquidarAsync(api, empresa, "ANT001", ct);

        var log = logs.Todo;
        log.Should().Contain(RepositorioConsultasRunt.MarcaLogReuso, "el reuso queda en el log (si no, la prueba no prueba nada)");
        log.Should().Contain(segundo.ConsultaRuntId!.Value.ToString());
        log.Should().NotContain("ANT001").And.NotContain(datos.Correo!).And.NotContain(datos.Telefono!).And.NotContain(datos.Direccion!)
            .And.NotContain(datos.NumeroDocumento!).And.NotContain(datos.NombrePropietario!);
    }

    [Fact]
    public async Task Relanzar_un_DATOS_INCOMPLETOS_el_mismo_dia_fuerza_una_consulta_nueva_que_pasa_a_ser_la_del_dia()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba { Responder = _ => new ConsultaRunt.Encontrado(RuntDePrueba.Cundinamarca(conCorreo: false)) };
        await using var api = await M.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["LHQ479"], ct);
        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);
        var incompleto = await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct);
        incompleto.Estado.Should().Be(EstadoItem.DatosIncompletos);
        incompleto.ConsultaRuntId.Should().NotBeNull("DATOS_INCOMPLETOS también enlaza la consulta que usó");
        runt.Responder = _ => new ConsultaRunt.Encontrado(RuntDePrueba.Antioquia());

        await RelanzarSinProcesarAsync(api, empresa, lote, items[0], ct);
        (await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct)).ConsultaRuntId.Should().BeNull("relanzar suelta la consulta del intento anterior");
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        runt.Llamadas.Should().HaveCount(2, "relanzar desde DATOS_INCOMPLETOS va al RUNT aunque haya consulta del día");
        var filas = await ConsultasAsync(api, empresa, ct);
        filas.Should().HaveCount(2);
        var fila = await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct);
        fila.Estado.Should().Be(EstadoItem.Enviado, "usa el dato corregido del RUNT");
        fila.ConsultaRuntId.Should().Be(filas.OrderBy(f => f.ConsultadoEn).ThenBy(f => f.Id).Last().Id);

        var otro = await LiquidarAsync(api, empresa, "LHQ479", ct);
        runt.Llamadas.Should().HaveCount(2, "la consulta forzada pasa a ser la del día");
        otro.ConsultaRuntId.Should().Be(fila.ConsultaRuntId);
    }

    [Fact]
    public async Task Relanzar_otro_estado_el_mismo_dia_reutiliza_la_consulta()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba();
        await using var api = await M.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (lote, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001"], ct);
        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);
        var enviado = await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct);
        enviado.Estado.Should().Be(EstadoItem.Enviado);
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == items[0]).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Estado, EstadoItem.Error)
                .SetProperty(i => i.ErrorClase, ClaseError.Reintentable)
                .SetProperty(i => i.ErrorCodigo, TransicionesItem.CodigoRuntNoDisponible), ct);
        }

        await RelanzarSinProcesarAsync(api, empresa, lote, items[0], ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        runt.Llamadas.Should().ContainSingle("relanzar un ERROR reintentable el mismo día reutiliza la consulta");
        var fila = await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct);
        fila.NumeroIntento.Should().Be(2);
        fila.Estado.Should().Be(EstadoItem.Enviado);
        fila.ConsultaRuntId.Should().Be(enviado.ConsultaRuntId);
    }

    /// <summary>Una liquidación individual de <paramref name="placa"/> despachada y procesada; devuelve el ítem como quedó.</summary>
    private static async Task<LiquidacionItem> LiquidarAsync(ApiDePrueba api, Guid empresa, string placa, CancellationToken ct)
    {
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, [placa], ct);
        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);
        return await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct);
    }

    private static async Task<ConsultaRuntDelDia> ObtenerAsync(ApiDePrueba api, Guid empresa, string placa, bool forzar, CancellationToken ct)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<RepositorioConsultasRunt>().ObtenerAsync(empresa, placa, forzar, ct);
    }

    private static async Task<List<ConsultaRuntGuardada>> ConsultasAsync(ApiDePrueba api, Guid empresa, CancellationToken ct)
    {
        await using var db = api.Contexto(empresa);
        return await db.Set<ConsultaRuntGuardada>().AsNoTracking().ToListAsync(ct);
    }

    /// <summary>POST relanzar sin procesar la cola: el ítem queda en vuelo con su evento en la outbox.</summary>
    private static async Task RelanzarSinProcesarAsync(ApiDePrueba api, Guid empresa, Guid lote, Guid item, CancellationToken ct)
    {
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: Gestor))
            .PostAsync($"{Program.Prefijo}/liquidaciones/{lote}/items/{item}/relanzar", null, ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Las dos liquidaciones son de Antioquia y la primera sigue en el scraper; aquí se mira el reuso del RUNT, no el cupo.</summary>
    private static void DosPorDepartamento(Microsoft.AspNetCore.Builder.WebApplicationBuilder b) =>
        b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [OpcionesEjecucion.Seccion + ":MaxPorDepartamento"] = "2",
        });
}
