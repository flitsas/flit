using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15195 — columnas del contrato del servicio: nulas en servicios existentes y migración reversible.</summary>
public sealed class ContratoServicioMigracionTests : BaseEfimera
{
    private const string Anterior = "20261204150507_LlenarPrecioPactadoHabilitaciones";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static readonly string[] Columnas = ["contrato", "contrato_origen", "contrato_probado_en"];

    private async Task SembrarServicioAnteriorAsync(CancellationToken ct)
    {
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """
            INSERT INTO iruc.providers (id, name, base_url, auth_type, created_at, created_by)
            VALUES ('11111111-1111-1111-1111-111111111111', 'Proveedor', 'https://api.proveedor.test', 'Bearer', now(), 'sistema');
            INSERT INTO iruc.catalog_services (id, code, name, category, status, provider_id, parameters, response_map, created_at, created_by)
            VALUES ('22222222-2222-2222-2222-222222222222', 'SERV-ANTES', 'Servicio anterior', 'Consultas', 'Activo',
                    '11111111-1111-1111-1111-111111111111', '[]', '[]', now(), 'sistema');
            """, ct);
    }

    [Fact]
    public async Task ServiciosExistentes_SiguenValidos_ConContratoNulo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);
        await SembrarServicioAnteriorAsync(ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);

        await using var lectura = NuevoContexto();
        var servicio = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .SingleAsync(lectura.Servicios, s => s.Codigo == "SERV-ANTES", ct);
        servicio.Contrato.Should().BeNull();
        servicio.ContratoOrigen.Should().BeNull();
        servicio.ContratoProbadoEn.Should().BeNull();
    }

    [Fact]
    public async Task ContratoProbado_SeGuardaConOrigenYFecha_YElTeoricoNoLlevaFecha()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAnteriorAsync(ct);

        await using (var db = NuevoContexto())
        {
            var s = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.Servicios, x => x.Codigo == "SERV-ANTES", ct);
            s.RegistrarContrato("""{"campos":[{"ruta":"placa","tipo":"string","ejemplo":"A***9"}]}""", OrigenContrato.Probado, Ahora);
            await db.SaveChangesAsync(ct);
        }

        await using (var lectura = NuevoContexto())
        {
            var s = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(lectura.Servicios, x => x.Codigo == "SERV-ANTES", ct);
            s.ContratoOrigen.Should().Be(OrigenContrato.Probado);
            s.ContratoProbadoEn.Should().Be(Ahora);
            s.Contrato.Should().Contain("campos");
        }

        (await ApoyoMigraciones.EscalarAsync<string>(ConexionBase, "SELECT contrato_origen FROM iruc.catalog_services", ct)).Should().Be("probado");

        await using (var db = NuevoContexto())
        {
            var s = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(db.Servicios, x => x.Codigo == "SERV-ANTES", ct);
            s.RegistrarContrato("""{"campos":[]}""", OrigenContrato.Teorico, Ahora);
            await db.SaveChangesAsync(ct);
        }
        (await ApoyoMigraciones.EscalarAsync<string>(ConexionBase, "SELECT contrato_probado_en::text FROM iruc.catalog_services", ct)).Should().BeNull();
    }

    [Fact]
    public async Task OrigenFueraDeCatalogo_LoRechazaLaBase()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAnteriorAsync(ct);

        var act = () => ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.catalog_services SET contrato_origen='otro'", ct);

        await act.Should().ThrowAsync<Npgsql.PostgresException>();
    }

    [Fact]
    public async Task Revertir_QuitaLasColumnas_YConservaElServicio()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarServicioAnteriorAsync(ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);

        foreach (var columna in Columnas)
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "catalog_services", columna, ct)).Should().BeFalse(columna);
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.catalog_services", ct)).Should().Be(1);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);
        foreach (var columna in Columnas)
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "catalog_services", columna, ct)).Should().BeTrue(columna);
    }
}
