using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Ejecucion;

/// <summary>
/// El POST al scraper no pasa el tope del departamento (la excepción de <see cref="OpcionesEjecucion.PorDepartamento"/> o, sin ella,
/// <see cref="OpcionesEjecucion.MaxPorDepartamento"/>). Al cerrar una, entra la siguiente. Dos departamentos distintos salen en la
/// misma pasada. La placa que espera cupo tampoco pasa la concurrencia de la compañía al salir, y un reintento programado de un
/// departamento lleno espera igual.
/// </summary>
public sealed class CupoDepartamentoDespachoTests
{
    [Fact]
    public async Task No_hay_segundo_post_del_mismo_departamento_hasta_que_el_primero_termina()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        var runt = new RuntDePrueba();
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, runt, configurar: b => Topes(b, general: 1, antioquia: 1));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "ANT002"], ct);

        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(1);
        var filas = new List<LiquidacionItem>();
        foreach (var id in items)
            filas.Add(await EntornoEjecucion.ItemAsync(api, empresa, id, ct));
        var enviado = filas.Should().ContainSingle(i => i.Estado == EstadoItem.Enviado).Subject;
        var espera = filas.Should().ContainSingle(i => i.Estado == EstadoItem.Pendiente).Subject;
        espera.DepartamentoCodigo.Should().Be("05");
        espera.ConsultaRuntId.Should().NotBeNull("ADR-0098: la placa aparcada enlaza la consulta del RUNT que ya hizo");
        var consultaAparcada = espera.ConsultaRuntId;

        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == enviado.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Estado, EstadoItem.Exitoso), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorEnvio>().LlenarAsync(ct)).Should().Be(1);

        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2);
        var reanudado = await EntornoEjecucion.ItemAsync(api, empresa, espera.Id, ct);
        reanudado.Estado.Should().Be(EstadoItem.Enviado);
        reanudado.ConsultaRuntId.Should().Be(consultaAparcada, "la reanudación usa la misma consulta del día");
        runt.Llamadas.Count(l => l.Placa == "ANT001").Should().Be(1, "ADR-0098: una sola consulta al RUNT por placa al aparcar y reanudar");
        runt.Llamadas.Count(l => l.Placa == "ANT002").Should().Be(1, "ADR-0098: una sola consulta al RUNT por placa al aparcar y reanudar");
    }

    [Fact]
    public async Task Dos_departamentos_distintos_salen_en_la_misma_pasada()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        var runt = new RuntDePrueba
        {
            Responder = placa => new ConsultaRunt.Encontrado(
                placa.StartsWith("CUN", StringComparison.Ordinal) ? RuntDePrueba.Cundinamarca() : RuntDePrueba.Antioquia()),
        };
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "CUN001"], ct);

        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2);
    }

    [Fact]
    public async Task La_excepcion_del_departamento_deja_enviar_hasta_su_tope_y_el_relleno_tambien()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, new RuntDePrueba(), configurar: b => Topes(b, general: 1, antioquia: 2));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "ANT002", "ANT003", "ANT004"], ct);

        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2, "Antioquia admite 2 en el scraper aunque el general sea 1");
        var filas = new List<LiquidacionItem>();
        foreach (var id in items)
            filas.Add(await EntornoEjecucion.ItemAsync(api, empresa, id, ct));
        filas.Count(i => i.Estado == EstadoItem.Enviado).Should().Be(2);
        filas.Count(i => i.Estado == EstadoItem.Pendiente).Should().Be(2);

        var enviados = filas.Where(i => i.Estado == EstadoItem.Enviado).Select(i => i.Id).ToList();
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => enviados.Contains(i.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Estado, EstadoItem.Exitoso), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorEnvio>().LlenarAsync(ct)).Should().Be(2, "el relleno también usa el tope de Antioquia");
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(4);
    }

    [Fact]
    public async Task El_cupo_de_envio_no_pasa_la_concurrencia_por_empresa()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        var runt = new RuntDePrueba
        {
            Responder = placa => new ConsultaRunt.Encontrado(
                placa.StartsWith("CUN", StringComparison.Ordinal) ? RuntDePrueba.Cundinamarca() : RuntDePrueba.Antioquia()),
        };
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, runt, configurar: b => Topes(b, general: 1, antioquia: 1, porEmpresa: 1));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "ANT002", "CUN001", "CUN002"], ct);

        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2, "una placa por departamento en el scraper");
        var filas = new List<LiquidacionItem>();
        foreach (var id in items)
            filas.Add(await EntornoEjecucion.ItemAsync(api, empresa, id, ct));
        filas.Count(i => i.Estado == EstadoItem.Pendiente && i.DepartamentoCodigo is not null).Should().Be(2);
        var enviados = filas.Where(i => i.Estado == EstadoItem.Enviado).Select(i => i.Id).ToList();
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => enviados.Contains(i.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Estado, EstadoItem.Exitoso), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorEnvio>().LlenarAsync(ct)).Should()
                .Be(1, "los dos departamentos tienen hueco, pero la compañía solo admite una placa en vuelo");
        await using (var db = api.Contexto(empresa))
            (await db.Set<LiquidacionItem>().CountAsync(i => DespachadorCredito.EnVuelo.Contains(i.Estado), ct)).Should().Be(1);

        await EntornoEjecucion.ProcesarColaAsync(api, ct);
        EntornoEjecucion.Envios(proveedor).Should().Be(4, "la segunda sale cuando la primera deja el crédito");
    }

    [Fact]
    public async Task El_reintento_programado_de_un_departamento_en_su_tope_espera_a_que_se_libere_el_cupo()
    {
        var ct = TestContext.Current.CancellationToken;
        var proveedor = EntornoEjecucion.ProveedorQueAcepta();
        await using var api = await EntornoEjecucion.ConApiAsync(proveedor, new RuntDePrueba(), configurar: b => Topes(b, general: 1, antioquia: 1));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["ANT001", "ANT002"], ct);
        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);
        var filas = new List<LiquidacionItem>();
        foreach (var id in items)
            filas.Add(await EntornoEjecucion.ItemAsync(api, empresa, id, ct));
        var enviado = filas.Single(i => i.Estado == EstadoItem.Enviado);
        var espera = filas.Single(i => i.Estado == EstadoItem.Pendiente);
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == espera.Id).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Estado, EstadoItem.ReintentoProgramado)
                .SetProperty(i => i.ProximoIntentoEn, DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
        }

        await EntornoEjecucion.ReconciliarAsync(api, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(1, "Antioquia sigue con su placa en el scraper");
        var tras = await EntornoEjecucion.ItemAsync(api, empresa, espera.Id, ct);
        tras.Estado.Should().Be(EstadoItem.Pendiente);
        tras.DepartamentoCodigo.Should().Be("05");

        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => i.Id == enviado.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Estado, EstadoItem.Exitoso), ct);
        }

        await EntornoEjecucion.ReconciliarAsync(api, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);

        EntornoEjecucion.Envios(proveedor).Should().Be(2);
        (await EntornoEjecucion.ItemAsync(api, empresa, espera.Id, ct)).Estado.Should().Be(EstadoItem.Enviado);
    }

    [Fact]
    public async Task El_tope_del_departamento_se_compara_sin_espacios_en_el_codigo_guardado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba(),
            configurar: b => Topes(b, general: 1, antioquia: 1, excepcion: ("5", 2)));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, ["DEP001", "DEP002"], ct);
        await using (var db = api.Contexto(empresa))
        {
            await db.Set<LiquidacionItem>().Where(i => items.Contains(i.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.DepartamentoCodigo, "5 "), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorEnvio>().LlenarAsync(ct)).Should()
                .Be(2, "la excepción «5» aplica al código guardado «5 »");
    }

    /// <summary>Tope general y excepción de Antioquia (05, el departamento que devuelve <see cref="RuntDePrueba"/> por defecto); crédito holgado.</summary>
    private static void Topes(
        Microsoft.AspNetCore.Builder.WebApplicationBuilder b, int general, int antioquia, int porEmpresa = 8, (string Codigo, int Tope)? excepcion = null)
    {
        var claves = new Dictionary<string, string?>
        {
            [OpcionesEjecucion.Seccion + ":MaxPorDepartamento"] = general.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [OpcionesEjecucion.Seccion + ":PorDepartamento:05"] = antioquia.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [OpcionesEjecucion.Seccion + ":ConcurrenciaPorEmpresa"] = porEmpresa.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [OpcionesEjecucion.Seccion + ":ConcurrenciaGlobal"] = "8",
        };
        if (excepcion is { } e)
            claves[OpcionesEjecucion.Seccion + ":PorDepartamento:" + e.Codigo] = e.Tope.ToString(System.Globalization.CultureInfo.InvariantCulture);
        b.Configuration.AddInMemoryCollection(claves);
    }
}
