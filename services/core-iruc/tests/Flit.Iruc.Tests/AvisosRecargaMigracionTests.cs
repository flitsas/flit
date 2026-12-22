using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15184 — tabla de avisos de recarga: esquema, FK indexada, tenant_id, avisos de cupo intactos y reversión.</summary>
public sealed class AvisosRecargaMigracionTests : BaseEfimera
{
    private const string Anterior = "20261204150507_LlenarPrecioPactadoHabilitaciones";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Tenant = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private const string DefinicionCupo = """
        SELECT coalesce(string_agg(column_name || ':' || data_type || ':' || is_nullable, ',' ORDER BY column_name), '')
             || '|' || (SELECT coalesce(string_agg(indexdef, ';' ORDER BY indexname), '') FROM pg_indexes WHERE schemaname='iruc' AND tablename='quota_alerts')
        FROM information_schema.columns WHERE table_schema='iruc' AND table_name='quota_alerts'
        """;

    private async Task<Guid> SembrarRecargaAsync(CancellationToken ct)
    {
        await using var db = NuevoContexto();
        var h = Habilitacion.Crear(Tenant, "Cliente", Guid.NewGuid(), 100, 10, new DateOnly(2026, 12, 1), null, null, "sistema", Ahora);
        // El servicio de la habilitación debe existir (FK): se inserta por SQL el catálogo mínimo.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, $"""
            INSERT INTO iruc.providers (id, name, base_url, auth_type, created_at, created_by)
            VALUES ('11111111-1111-1111-1111-111111111111', 'Proveedor', 'https://api.proveedor.test', 'Bearer', now(), 'sistema');
            INSERT INTO iruc.catalog_services (id, code, name, category, status, provider_id, parameters, response_map, created_at, created_by)
            VALUES ('{h.ServicioId}', 'SERV-1', 'Servicio', 'Consultas', 'Activo', '11111111-1111-1111-1111-111111111111', '[]', '[]', now(), 'sistema');
            """, ct);
        db.Habilitaciones.Add(h);
        var recarga = h.Recargar(200, "admin", Ahora);
        db.Recargas.Add(recarga);
        await db.SaveChangesAsync(ct);
        return recarga.Id;
    }

    [Fact]
    public async Task TablaCreada_ConTenantFkEIndices()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;

        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "avisos_recarga", ct)).Should().BeTrue();
        foreach (var columna in new[] { "id", "recarga_id", "tenant_id", "destinatario", "estado", "intentos", "creado_en", "enviado_en" })
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "avisos_recarga", columna, ct)).Should().BeTrue(columna);
        (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, "uq_avisos_recarga_recarga_id_destinatario", ct)).Should().BeTrue();
        (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, "ix_avisos_recarga_tenant_id", ct)).Should().BeTrue();
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase,
            "SELECT count(*) FROM pg_constraint WHERE conname='fk_avisos_recarga_recharges' AND contype='f'", ct)).Should().Be(1);
    }

    [Fact]
    public async Task AvisoDeRecarga_SeGuarda_NormalizaElCorreo_YNoSeRepiteParaLaMismaRecarga()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var recargaId = await SembrarRecargaAsync(ct);

        await using (var db = NuevoContexto())
        {
            var recarga = await db.Recargas.SingleAsync(r => r.Id == recargaId, ct);
            db.AvisosRecarga.Add(AvisoRecarga.Crear(recarga, "  Contabilidad@Cliente.CO ", Ahora));
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NuevoContexto())
        {
            var aviso = await db.AvisosRecarga.SingleAsync(ct);
            aviso.Destinatario.Should().Be("contabilidad@cliente.co");
            aviso.TenantId.Should().Be(Tenant);
            aviso.Estado.Should().Be(EstadoAviso.Pendiente);
            aviso.RegistrarFallo("sin conexión", Ahora);
            aviso.Intentos.Should().Be(1);
            await db.SaveChangesAsync(ct);
        }

        await using (var db = NuevoContexto())
        {
            var recarga = await db.Recargas.SingleAsync(r => r.Id == recargaId, ct);
            db.AvisosRecarga.Add(AvisoRecarga.Crear(recarga, "contabilidad@cliente.co", Ahora));
            var act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [Fact]
    public void DestinatarioInvalido_SeRechaza()
    {
        var h = Habilitacion.Crear(Tenant, "Cliente", Guid.NewGuid(), 100, 10, new DateOnly(2026, 12, 1), null, null, "sistema", Ahora);
        var recarga = h.Recargar(200, "admin", Ahora);

        var act = () => AvisoRecarga.Crear(recarga, "no-es-correo", Ahora);

        act.Should().Throw<ArgumentException>();
        AvisoRecarga.NormalizarCorreo("a@b.co ").Should().Be("a@b.co");
        AvisoRecarga.NormalizarCorreo(null).Should().BeNull();
    }

    [Fact]
    public async Task AvisosDeCupo_QuedanIntactos_ConLaMigracion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);
        var antes = await ApoyoMigraciones.EscalarAsync<string>(ConexionBase, DefinicionCupo, ct);

        // Solo hasta la migración de esta HU: las posteriores (p. ej. emails_count de HU #15134) sí pueden tocar quota_alerts.
        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, "20261218120300_HU15184_AvisosRecarga", ct);
        var despues = await ApoyoMigraciones.EscalarAsync<string>(ConexionBase, DefinicionCupo, ct);

        antes.Should().NotBeNullOrEmpty();
        despues.Should().Be(antes);
    }

    [Fact]
    public async Task Revertir_QuitaLaTabla_YConservaLasRecargas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarRecargaAsync(ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);

        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "avisos_recarga", ct)).Should().BeFalse();
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.recharges", ct)).Should().Be(1);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);
        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "avisos_recarga", ct)).Should().BeTrue();
    }
}
