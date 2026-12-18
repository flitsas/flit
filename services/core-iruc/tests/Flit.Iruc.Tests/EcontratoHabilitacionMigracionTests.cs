using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15179 — referencia del econtrato en la habilitación: columnas nulas, saneo del nombre y migración reversible.</summary>
public sealed class EcontratoHabilitacionMigracionTests : BaseEfimera
{
    private const string Anterior = "20261204150507_LlenarPrecioPactadoHabilitaciones";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Tenant = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly string[] Columnas = ["econtrato_clave", "econtrato_nombre", "econtrato_tamano", "econtrato_cargado_en"];

    private async Task SembrarHabilitacionAnteriorAsync(CancellationToken ct) =>
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, $"""
            INSERT INTO iruc.providers (id, name, base_url, auth_type, created_at, created_by)
            VALUES ('11111111-1111-1111-1111-111111111111', 'Proveedor', 'https://api.proveedor.test', 'Bearer', now(), 'sistema');
            INSERT INTO iruc.catalog_services (id, code, name, category, status, provider_id, parameters, response_map, created_at, created_by)
            VALUES ('22222222-2222-2222-2222-222222222222', 'SERV-1', 'Servicio', 'Consultas', 'Activo',
                    '11111111-1111-1111-1111-111111111111', '[]', '[]', now(), 'sistema');
            INSERT INTO iruc.enablements (id, tenant_id, customer_name, service_id, unit_price, quota_total, balance, cycle, period_start, status, created_at, created_by)
            VALUES ('44444444-4444-4444-4444-444444444444', '{Tenant}', 'Cliente', '22222222-2222-2222-2222-222222222222', 100, 10, 0, 1, '2026-12-01', 1, now(), 'sistema');
            """, ct);

    [Fact]
    public async Task HabilitacionesExistentes_SiguenValidas_ConEcontratoNulo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);
        await SembrarHabilitacionAnteriorAsync(ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);

        await using var lectura = NuevoContexto();
        var h = await lectura.Habilitaciones.SingleAsync(ct);
        h.TieneEcontrato.Should().BeFalse();
        h.EcontratoClave.Should().BeNull();
        h.EcontratoNombre.Should().BeNull();
        h.EcontratoTamano.Should().BeNull();
        h.EcontratoCargadoEn.Should().BeNull();
        h.NombreCliente.Should().Be("Cliente");
    }

    [Fact]
    public async Task RegistrarEcontrato_GuardaLaReferencia_YQuitarlaLaDejaNula()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarHabilitacionAnteriorAsync(ct);
        var clave = ReferenciaEjemplo();

        await using (var db = NuevoContexto())
        {
            var h = await db.Habilitaciones.SingleAsync(ct);
            h.RegistrarEcontrato(clave, @"C:\docs\contratos\Econtrato 2026.pdf", 2048, Ahora);
            await db.SaveChangesAsync(ct);
        }

        await using (var lectura = NuevoContexto())
        {
            var h = await lectura.Habilitaciones.SingleAsync(ct);
            h.EcontratoClave.Should().Be(clave);
            h.EcontratoNombre.Should().Be("Econtrato 2026.pdf");
            h.EcontratoTamano.Should().Be(2048);
            h.EcontratoCargadoEn.Should().Be(Ahora);
            h.TieneEcontrato.Should().BeTrue();
        }

        await using (var db = NuevoContexto())
        {
            var h = await db.Habilitaciones.SingleAsync(ct);
            h.QuitarEcontrato();
            await db.SaveChangesAsync(ct);
        }

        await using var final = NuevoContexto();
        (await final.Habilitaciones.SingleAsync(ct)).TieneEcontrato.Should().BeFalse();
    }

    [Theory]
    [InlineData("../../etc/pasa.pdf", "pasa.pdf")]
    [InlineData("C:\\a\\b\\c.pdf", "c.pdf")]
    [InlineData("  nombre\u0000con\tcontrol.pdf ", "nombreconcontrol.pdf")]
    public void SanearNombreArchivo_QuitaRutasYControl(string entrada, string esperado) =>
        Habilitacion.SanearNombreArchivo(entrada).Should().Be(esperado);

    [Fact]
    public void RegistrarEcontrato_SinNombreOSinTamano_Falla()
    {
        var h = Habilitacion.Crear(Tenant, "Cliente", Guid.NewGuid(), 100, 10, new DateOnly(2026, 12, 1), null, null, "sistema", Ahora);

        var sinNombre = () => h.RegistrarEcontrato(ReferenciaEjemplo(), "../", 10, Ahora);
        var sinTamano = () => h.RegistrarEcontrato(ReferenciaEjemplo(), "a.pdf", 0, Ahora);

        sinNombre.Should().Throw<ArgumentException>();
        sinTamano.Should().Throw<ArgumentException>();
        h.TieneEcontrato.Should().BeFalse();
    }

    [Fact]
    public async Task LaBase_RechazaReferenciaIncompleta_YNombreConRuta()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarHabilitacionAnteriorAsync(ct);

        var incompleta = () => ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.enablements SET econtrato_clave='x'", ct);
        var conRuta = () => ApoyoMigraciones.EjecutarAsync(ConexionBase,
            "UPDATE iruc.enablements SET econtrato_clave='x', econtrato_nombre='a/b.pdf', econtrato_tamano=1, econtrato_cargado_en=now()", ct);

        await incompleta.Should().ThrowAsync<PostgresException>();
        await conRuta.Should().ThrowAsync<PostgresException>();
    }

    [Fact]
    public async Task Revertir_QuitaLasColumnas_YConservaLaHabilitacion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarHabilitacionAnteriorAsync(ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);

        foreach (var columna in Columnas)
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "enablements", columna, ct)).Should().BeFalse(columna);
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.enablements", ct)).Should().Be(1);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);
        foreach (var columna in Columnas)
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "enablements", columna, ct)).Should().BeTrue(columna);
    }

    private static string ReferenciaEjemplo() => $"iruc/{Tenant:D}/econtratos/{Guid.NewGuid():D}";
}
