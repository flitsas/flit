using System.Text.Json;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Seguridad;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15163 — consultas guardadas y placa normalizada en el consumo: esquema, backfill idempotente y reversión.</summary>
public sealed class ConsultasGuardadasMigracionTests : BaseEfimera
{
    private const string Anterior = "20261204150507_LlenarPrecioPactadoHabilitaciones";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Tenant = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Otro = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static CifradorCredenciales Cifrador() => new(CredencialesProveedorTests.Llaves((1, 7)));

    [Theory]
    [InlineData("abc123", "ABC123")]
    [InlineData(" ABC-12D ", "ABC12D")]
    [InlineData("r12345", "R12345")]
    [InlineData("12345678", null)]
    [InlineData("Juan Perez", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalizar_SoloAceptaFormasDePlaca(string? dato, string? esperado) =>
        PlacaConsulta.Normalizar(dato).Should().Be(esperado);

    [Fact]
    public async Task TablaCreada_ConTenantIndicesYNombreUnicoPorPropietario()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;

        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "consultas_guardadas", ct)).Should().BeTrue();
        foreach (var columna in new[] { "id", "tenant_id", "propietario", "nombre", "filtros", "columnas", "creada", "actualizada" })
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "consultas_guardadas", columna, ct)).Should().BeTrue(columna);
        (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, "uq_consultas_guardadas_tenant_id_propietario_nombre", ct)).Should().BeTrue();
        (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, "ix_usage_records_tenant_id_placa", ct)).Should().BeTrue();

        await using (var db = NuevoContexto())
        {
            db.ConsultasGuardadas.Add(ConsultaGuardada.Crear(Tenant, "usuario-1", "Mi consulta", """{"placa":"ABC123"}""", """["fecha","placa"]""", Ahora));
            await db.SaveChangesAsync(ct);
        }

        // Mismo nombre para otro propietario o en otra compañía: permitido. Repetido para el mismo propietario: rechazado.
        await using (var db = NuevoContexto())
        {
            db.ConsultasGuardadas.Add(ConsultaGuardada.Crear(Tenant, "usuario-2", "Mi consulta", "{}", "[]", Ahora));
            db.ConsultasGuardadas.Add(ConsultaGuardada.Crear(Otro, "usuario-1", "Mi consulta", "{}", "[]", Ahora));
            await db.SaveChangesAsync(ct);
        }
        await using (var db = NuevoContexto())
        {
            db.ConsultasGuardadas.Add(ConsultaGuardada.Crear(Tenant, "usuario-1", "Mi consulta", "{}", "[]", Ahora));
            var act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [Fact]
    public void ConsultaGuardada_ValidaNombreYJson()
    {
        var sinNombre = () => ConsultaGuardada.Crear(Tenant, "u", " ", "{}", "[]", Ahora);
        var sinFiltros = () => ConsultaGuardada.Crear(Tenant, "u", "n", "", "[]", Ahora);
        var sinTenant = () => ConsultaGuardada.Crear(Guid.Empty, "u", "n", "{}", "[]", Ahora);

        sinNombre.Should().Throw<ArgumentException>();
        sinFiltros.Should().Throw<ArgumentException>();
        sinTenant.Should().Throw<ArgumentException>();
    }

    private async Task<(Guid ConPlaca, Guid SinPlaca)> SembrarConsumosAsync(CifradorCredenciales cifrador, CancellationToken ct)
    {
        await using var db = NuevoContexto();
        var h = Habilitacion.Crear(Tenant, "Cliente", Guid.NewGuid(), 100, 10, new DateOnly(2026, 12, 1), null, null, "sistema", Ahora);
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, $"""
            INSERT INTO iruc.providers (id, name, base_url, auth_type, created_at, created_by)
            VALUES ('11111111-1111-1111-1111-111111111111', 'Proveedor', 'https://api.proveedor.test', 'Bearer', now(), 'sistema');
            INSERT INTO iruc.catalog_services (id, code, name, category, status, provider_id, parameters, response_map, created_at, created_by)
            VALUES ('{h.ServicioId}', 'SERV-1', 'Servicio', 'Consultas', 'Activo', '11111111-1111-1111-1111-111111111111', '[]', '[]', now(), 'sistema');
            """, ct);
        db.Habilitaciones.Add(h);

        var conPlaca = Consumo.Registrar(h, "u1", "web", ResultadoConsumo.Exitosa, 10, Ahora);
        conPlaca.AdjuntarContenido(cifrador.Cifrar(JsonSerializer.Serialize(new ContenidoConsulta("abc-123", "{}", null)), $"consumo:{conPlaca.Id:D}"));
        var sinPlaca = Consumo.Registrar(h, "u1", "web", ResultadoConsumo.Exitosa, 10, Ahora);
        sinPlaca.AdjuntarContenido(cifrador.Cifrar(JsonSerializer.Serialize(new ContenidoConsulta("12345678", "{}", null)), $"consumo:{sinPlaca.Id:D}"));
        db.Consumos.AddRange(conPlaca, sinPlaca);
        await db.SaveChangesAsync(ct);
        // Simula consumos anteriores a la columna: placa vacía.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.usage_records SET placa = NULL", ct);
        return (conPlaca.Id, sinPlaca.Id);
    }

    [Fact]
    public async Task Backfill_LlenaLaPlacaUnaVez_YLaSegundaCorridaNoCambiaNada()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var cifrador = Cifrador();
        var (conPlaca, sinPlaca) = await SembrarConsumosAsync(cifrador, ct);

        await using (var db = NuevoContexto())
            (await new BackfillPlacas(db, cifrador).EjecutarAsync(ct)).Should().Be(1);
        await using (var db = NuevoContexto())
            (await new BackfillPlacas(db, cifrador).EjecutarAsync(ct)).Should().Be(0);

        await using var lectura = NuevoContexto();
        (await lectura.Consumos.SingleAsync(c => c.Id == conPlaca, ct)).Placa.Should().Be("ABC123");
        (await lectura.Consumos.SingleAsync(c => c.Id == sinPlaca, ct)).Placa.Should().BeNull();
    }

    [Fact]
    public async Task Backfill_NoRompeConContenidoQueNoSePuedeAbrir()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarConsumosAsync(Cifrador(), ct);
        var otraLlave = new CifradorCredenciales(CredencialesProveedorTests.Llaves((1, 9)));

        await using var db = NuevoContexto();
        (await new BackfillPlacas(db, otraLlave).EjecutarAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task Backfill_Revertir_VaciaLaPlaca_SinPerderConsumos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var cifrador = Cifrador();
        await SembrarConsumosAsync(cifrador, ct);
        await using (var db = NuevoContexto())
            await new BackfillPlacas(db, cifrador).EjecutarAsync(ct);

        await using (var db = NuevoContexto())
            (await new BackfillPlacas(db, cifrador).RevertirAsync(ct)).Should().Be(1);

        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.usage_records", ct)).Should().Be(2);
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.usage_records WHERE placa IS NOT NULL", ct)).Should().Be(0);
    }

    [Fact]
    public async Task Revertir_QuitaTablaYColumna_YConservaLosConsumos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarConsumosAsync(Cifrador(), ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);

        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "consultas_guardadas", ct)).Should().BeFalse();
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "placa", ct)).Should().BeFalse();
        (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, "ix_usage_records_tenant_id_placa", ct)).Should().BeFalse();
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.usage_records", ct)).Should().Be(2);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);
        (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "usage_records", "placa", ct)).Should().BeTrue();
    }
}
