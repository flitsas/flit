using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// HU #14757: las resoluciones que trae la fuente (Verifik SIMIT) se guardan en el ciclo de ingesta: alta, sin duplicados,
/// aislamiento por empresa y agregado por NIT para el dashboard.
/// </summary>
public sealed class ResolucionesIngestaTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static ItemFuente ConResolucion(string comparendo, string resolucion, decimal total = 922115m, string? tipo = "1", string estado = "Cobro coactivo") => new()
    {
        Numero = comparendo,
        Placa = "ABC123",
        FechaImposicion = new DateOnly(2016, 7, 31),
        ValorTotal = total,
        EstadoFuente = estado,
        NumeroResolucion = resolucion,
        IdResolucion = "72318935",
        TipoResolucion = tipo,
        FechaResolucion = new DateOnly(2016, 8, 7),
    };

    private async Task<Guid> EmpresaConNit(string nit)
    {
        var empresa = Guid.NewGuid();
        var r = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]))
            .PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = nit }, TestContext.Current.CancellationToken);
        r.EnsureSuccessStatusCode();
        return empresa;
    }

    private Task<List<Resolucion>> Resoluciones(Guid empresa) =>
        api.EnDbAsync(db => db.Resoluciones.AsNoTracking().Where(r => r.TenantId == empresa).OrderBy(r => r.Numero).ToListAsync());

    [Fact]
    public async Task AC1_Alta_GuardaNumeroFechaTipoValorNitYComparendoDeOrigen()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900141001");
        api.Fuente.Respuestas["SimitNit:900141001"] = () => RespuestaFuente.Exitosa([ConResolucion("R-0001", "9485"), ConResolucion("R-0002", "9486", 100000m, "2")]);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var lista = await Resoluciones(empresa);
        lista.Should().HaveCount(2);
        var r = lista[0];
        (r.Numero, r.TipoResolucion, r.FechaResolucion, r.ValorTotal, r.NitConsultado, r.IdResolucionFuente, r.EstadoFuente)
            .Should().Be(("9485", "1", new DateOnly(2016, 8, 7), 922115m, "900141001", "72318935", "Cobro coactivo"));
        var comparendo = await api.EnDbAsync(db => db.Comparendos.AsNoTracking().SingleAsync(c => c.TenantId == empresa && c.NumeroNormalizado == "R0001"));
        (r.ComparendoId, r.IdentificacionMonitoreadaId).Should().Be((comparendo.Id, comparendo.IdentificacionMonitoreadaId));
        lista[1].ValorTotal.Should().Be(100000m);
    }

    [Fact]
    public async Task AC1_SinResolucion_NoCreaNada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900141002");
        api.Fuente.Respuestas["SimitNit:900141002"] = () => RespuestaFuente.Exitosa([new ItemFuente { Numero = "R-0010", ValorTotal = 1000m }]);

        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await Resoluciones(empresa)).Should().BeEmpty();
    }

    [Fact]
    public async Task AC2_SinDuplicados_LaSiguienteIngestaActualizaSusDatos()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900141003");
        api.Fuente.Respuestas["SimitNit:900141003"] = () => RespuestaFuente.Exitosa([ConResolucion("R-0020", "9500", 500000m, estado: "Pendiente de pago")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var primera = (await Resoluciones(empresa)).Should().ContainSingle().Subject;

        api.Fuente.Respuestas["SimitNit:900141003"] = () => RespuestaFuente.Exitosa([ConResolucion("R-0020", "9500", 650000m, "3", "Cobro coactivo")]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        var segunda = (await Resoluciones(empresa)).Should().ContainSingle("no se crea otra").Subject;
        segunda.Id.Should().Be(primera.Id);
        (segunda.ValorTotal, segunda.TipoResolucion, segunda.EstadoFuente).Should().Be((650000m, "3", "Cobro coactivo"));
        segunda.ActualizadoEn.Should().NotBeNull();
    }

    [Fact]
    public async Task AC3_Aislamiento_UnaEmpresaNoVeLasResolucionesDeOtra_YElMismoNumeroEsDeCadaUna()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = await EmpresaConNit("900141004");
        var b = await EmpresaConNit("900141005");
        api.Fuente.Respuestas["SimitNit:900141004"] = () => RespuestaFuente.Exitosa([ConResolucion("R-0030", "9600", 100m), ConResolucion("R-0031", "9601", 200m)]);
        api.Fuente.Respuestas["SimitNit:900141005"] = () => RespuestaFuente.Exitosa([ConResolucion("R-0040", "9600", 700m)]);

        await api.CicloAsync(CanalIngesta.SimitNit, a);
        await api.CicloAsync(CanalIngesta.SimitNit, b);

        (await Resoluciones(a)).Select(r => r.NitConsultado).Should().OnlyContain(n => n == "900141004").And.HaveCount(2);
        var deB = (await Resoluciones(b)).Should().ContainSingle("el número 9600 también es de la empresa B, sin chocar con A").Subject;
        deB.NitConsultado.Should().Be("900141005");
        (await api.EnDbAsync(db => db.ResumenPorNitAsync(a))).Should().Equal(new ResumenResolucionesNit("900141004", 2, 300m));
        (await api.EnDbAsync(db => db.ResumenPorNitAsync(b))).Should().Equal(new ResumenResolucionesNit("900141005", 1, 700m));
        (await api.EnDbAsync(db => db.ResumenPorNitAsync(Guid.NewGuid()))).Should().BeEmpty();
    }

    [Fact]
    public async Task ResumenPorNit_FiltraPorNit_YSumaValorYCantidad()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaConNit("900141006");
        api.Fuente.Respuestas["SimitNit:900141006"] = () => RespuestaFuente.Exitosa([ConResolucion("R-0050", "9700", 10m), ConResolucion("R-0051", "9701", 15.5m), ConResolucion("R-0052", "9702", 4m)]);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await api.EnDbAsync(db => db.ResumenPorNitAsync(empresa, "900141006"))).Should().Equal(new ResumenResolucionesNit("900141006", 3, 29.5m));
        (await api.EnDbAsync(db => db.ResumenPorNitAsync(empresa, "111"))).Should().BeEmpty();
    }
}

/// <summary>
/// HU #14757 AC4: la migración <c>GDC_ResolucionesHU14757</c> crea la tabla sobre una base sin ella y no toca los datos
/// existentes; el Down la quita. Sin Postgres se omite en local y falla en CI.
/// </summary>
public sealed class MigracionResolucionesTests : IAsyncLifetime
{
    private const string Anterior = "20261125155855_GDC_AsociacionLote";
    private const string Objetivo = "20261127184942_GDC_ResolucionesHU14757";
    private static readonly Guid Tenant = Guid.Parse("0199a000-0000-7000-8000-0000000000d1");

    private string _database = string.Empty;
    private string? _omitir;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_cmp_{Guid.NewGuid():N}"[..30] }.ConnectionString;
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_database).Database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException ex) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            _omitir = $"Postgres no alcanzable: {ex.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_omitir is not null)
            return;
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_database) { Database = "postgres" }.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(_database).Database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task AC4_MigracionAlArrancar_CreaLaTablaYNoCambiaLosDatosExistentes()
    {
        Assert.SkipWhen(_omitir is not null, _omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var conexion = new NpgsqlConnection(_database);
        await conexion.OpenAsync(ct);
        var opciones = new DbContextOptionsBuilder<ComparendosDb>()
            .UseNpgsql(conexion, n => n.MigrationsHistoryTable("__EFMigrationsHistory", ComparendosDb.Schema))
            .UseSnakeCaseNamingConvention()
            .Options;
        await using var db = new ComparendosDb(opciones);
        var migrador = db.GetService<IMigrator>();
        const string ExisteTabla = "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'comparendos' AND table_name = 'resolucion'";
        await migrador.MigrateAsync(Anterior, cancellationToken: ct);
        (await Escalar(conexion, ExisteTabla, ct)).Should().Be(0);

        await Ejecutar(conexion, "INSERT INTO comparendos.placa_monitoreada (id, tenant_id, placa, activo, origen_registro, creado_en) VALUES (gen_random_uuid(), @t, 'ABC123', true, 'ADMIN', now())", ct);

        await migrador.MigrateAsync(Objetivo, cancellationToken: ct);

        (await Escalar(conexion, ExisteTabla, ct)).Should().Be(1);
        (await Escalar(conexion, "SELECT count(*) FROM pg_indexes WHERE schemaname = 'comparendos' AND tablename = 'resolucion' AND indexname = 'ux_resolucion_tenant_numero'", ct)).Should().Be(1);
        (await Escalar(conexion, "SELECT count(*) FROM comparendos.placa_monitoreada WHERE tenant_id = @t AND placa = 'ABC123'", ct)).Should().Be(1, "los datos existentes no cambian");

        await migrador.MigrateAsync(Anterior, cancellationToken: ct);
        (await Escalar(conexion, ExisteTabla, ct)).Should().Be(0);
    }

    private static async Task Ejecutar(NpgsqlConnection conexion, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conexion);
        cmd.Parameters.AddWithValue("t", Tenant);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> Escalar(NpgsqlConnection conexion, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conexion);
        cmd.Parameters.AddWithValue("t", Tenant);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }
}
