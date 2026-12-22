using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15171 — programaciones de envío y cola de envíos: esquema, borrado en cascada, sin duplicar envíos y reversión.</summary>
public sealed class ProgramacionesConsultaMigracionTests : BaseEfimera
{
    private const string Anterior = "20261218120400_HU15163_ConsultasGuardadasYPlaca";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Tenant = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static ProgramacionConsulta Programacion(Guid consultaId, Periodicidad p = Periodicidad.Diaria, IEnumerable<int>? dias = null, int? diaMes = null) =>
        ProgramacionConsulta.Crear(Tenant, consultaId, p, dias, diaMes, new TimeOnly(7, 30), ["Gerencia@Cliente.co", "gerencia@cliente.co"],
            ["conta@cliente.co"], "Consulta diaria", "Hola", Ahora.AddDays(1));

    private async Task<Guid> SembrarConsultaAsync(CancellationToken ct)
    {
        await using var db = NuevoContexto();
        var c = ConsultaGuardada.Crear(Tenant, "usuario-1", "Mi consulta", "{}", "[]", Ahora);
        db.ConsultasGuardadas.Add(c);
        await db.SaveChangesAsync(ct);
        return c.Id;
    }

    [Fact]
    public async Task Tablas_ConTenantFkEIndices()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;

        foreach (var t in new[] { "programaciones_consulta", "envios_consulta" })
        {
            (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, t, ct)).Should().BeTrue(t);
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, t, "tenant_id", ct)).Should().BeTrue(t);
        }
        foreach (var c in new[] { "consulta_id", "periodicidad", "dias_semana", "dia_mes", "hora", "para", "cc", "asunto", "cuerpo", "activa", "proxima_ejecucion", "ultimo_envio" })
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "programaciones_consulta", c, ct)).Should().BeTrue(c);
        foreach (var c in new[] { "programacion_id", "estado", "intentos", "claim_hasta" })
            (await ApoyoMigraciones.ExisteColumnaAsync(ConexionBase, "envios_consulta", c, ct)).Should().BeTrue(c);
        foreach (var i in new[] { "ix_programaciones_consulta_consulta_id", "ix_programaciones_consulta_proxima_ejecucion", "uq_envios_consulta_programacion_id_programada_para" })
            (await ApoyoMigraciones.ExisteIndiceAsync(ConexionBase, i, ct)).Should().BeTrue(i);
        (await ApoyoMigraciones.EscalarAsync<string>(ConexionBase,
            "SELECT indexdef FROM pg_indexes WHERE indexname='ix_programaciones_consulta_proxima_ejecucion'", ct)).Should().Contain("WHERE activa");
    }

    [Fact]
    public async Task Programacion_SeGuarda_ConCorreosNormalizadosSinDuplicados()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var consultaId = await SembrarConsultaAsync(ct);

        await using (var db = NuevoContexto())
        {
            db.ProgramacionesConsulta.Add(Programacion(consultaId, Periodicidad.Semanal, [3, 1, 3]));
            await db.SaveChangesAsync(ct);
        }

        await using var lectura = NuevoContexto();
        var p = await lectura.ProgramacionesConsulta.SingleAsync(ct);
        p.Para.Should().Equal("gerencia@cliente.co");
        p.Cc.Should().Equal("conta@cliente.co");
        p.DiasSemana.Should().Equal(1, 3);
        p.Hora.Should().Be(new TimeOnly(7, 30));
        p.Activa.Should().BeTrue();
        p.Periodicidad.Should().Be(Periodicidad.Semanal);
    }

    [Fact]
    public async Task BorrarLaConsulta_BorraEnCascada_LaProgramacionYSusEnvios()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var consultaId = await SembrarConsultaAsync(ct);
        await using (var db = NuevoContexto())
        {
            var p = Programacion(consultaId);
            db.ProgramacionesConsulta.Add(p);
            db.EnviosConsulta.Add(EnvioConsulta.Crear(p, Ahora.AddDays(1)));
            db.EnviosConsulta.Add(EnvioConsulta.Crear(p, Ahora.AddDays(2)));
            await db.SaveChangesAsync(ct);
        }

        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "DELETE FROM iruc.consultas_guardadas", ct);

        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.programaciones_consulta", ct)).Should().Be(0);
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.envios_consulta", ct)).Should().Be(0);
    }

    [Fact]
    public async Task UnaEjecucion_NoSeDuplica_ParaLaMismaProgramacion()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var consultaId = await SembrarConsultaAsync(ct);
        ProgramacionConsulta p;
        await using (var db = NuevoContexto())
        {
            p = Programacion(consultaId);
            db.ProgramacionesConsulta.Add(p);
            db.EnviosConsulta.Add(EnvioConsulta.Crear(p, Ahora.AddDays(1)));
            await db.SaveChangesAsync(ct);
        }

        await using var otro = NuevoContexto();
        otro.EnviosConsulta.Add(EnvioConsulta.Crear(p, Ahora.AddDays(1)));
        var act = () => otro.SaveChangesAsync(ct);

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task LaBase_RechazaProgramacionesIncoherentes()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var consultaId = await SembrarConsultaAsync(ct);
        string Insertar(string periodicidad, string dias, string? diaMes, string para) => $$"""
            INSERT INTO iruc.programaciones_consulta (id, tenant_id, consulta_id, periodicidad, dias_semana, dia_mes, hora, para, cc, asunto, activa, alcance_tenant_id)
            VALUES (gen_random_uuid(), '{{Tenant}}', '{{consultaId}}', '{{periodicidad}}', '{{dias}}', {{diaMes ?? "NULL"}}, '07:00', '{{para}}', '{}', 'a', true, '{{Tenant}}')
            """;

        var semanalSinDias = () => ApoyoMigraciones.EjecutarAsync(ConexionBase, Insertar("semanal", "{}", null, "{a@b.co}"), ct);
        var mensualSinDia = () => ApoyoMigraciones.EjecutarAsync(ConexionBase, Insertar("mensual", "{}", null, "{a@b.co}"), ct);
        var sinDestinatarios = () => ApoyoMigraciones.EjecutarAsync(ConexionBase, Insertar("diaria", "{}", null, "{}"), ct);
        var periodicidadRara = () => ApoyoMigraciones.EjecutarAsync(ConexionBase, Insertar("anual", "{}", null, "{a@b.co}"), ct);

        await semanalSinDias.Should().ThrowAsync<Npgsql.PostgresException>();
        await mensualSinDia.Should().ThrowAsync<Npgsql.PostgresException>();
        await sinDestinatarios.Should().ThrowAsync<Npgsql.PostgresException>();
        await periodicidadRara.Should().ThrowAsync<Npgsql.PostgresException>();
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, Insertar("mensual", "{}", "15", "{a@b.co}"), ct);
    }

    [Fact]
    public void Dominio_ValidaPeriodicidadDestinatariosYAsunto()
    {
        var c = Guid.NewGuid();

        var semanalSinDias = () => Programacion(c, Periodicidad.Semanal);
        var diaFuera = () => Programacion(c, Periodicidad.Mensual, diaMes: 32);
        var diasEnDiaria = () => Programacion(c, Periodicidad.Diaria, [1]);
        var correoMalo = () => ProgramacionConsulta.Crear(Tenant, c, Periodicidad.Diaria, null, null, new TimeOnly(7, 0), ["no-es-correo"], null, "a", null, null);
        var sinAsunto = () => ProgramacionConsulta.Crear(Tenant, c, Periodicidad.Diaria, null, null, new TimeOnly(7, 0), ["a@b.co"], null, " ", null, null);

        semanalSinDias.Should().Throw<ArgumentException>();
        diaFuera.Should().Throw<ArgumentException>();
        diasEnDiaria.Should().Throw<ArgumentException>();
        correoMalo.Should().Throw<ArgumentException>();
        sinAsunto.Should().Throw<ArgumentException>();
        ProgramacionConsulta.TopeFilas.Should().Be(200);
    }

    [Fact]
    public void Envio_ElArrendamientoVigenteBloqueaAOtro_YVencidoSePuedeTomar()
    {
        var p = Programacion(Guid.NewGuid());
        var envio = EnvioConsulta.Crear(p, Ahora);

        envio.TomarArrendamiento(Ahora, TimeSpan.FromMinutes(5)).Should().BeTrue();
        envio.TomarArrendamiento(Ahora.AddMinutes(1), TimeSpan.FromMinutes(5)).Should().BeFalse();
        envio.TomarArrendamiento(Ahora.AddMinutes(6), TimeSpan.FromMinutes(5)).Should().BeTrue();
        envio.Intentos.Should().Be(2);
        envio.MarcarEnviado(Ahora.AddMinutes(7));
        envio.TomarArrendamiento(Ahora.AddHours(1), TimeSpan.FromMinutes(5)).Should().BeFalse();
    }

    [Fact]
    public async Task Revertir_QuitaLasTablas_YConservaLasConsultasGuardadas()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await SembrarConsultaAsync(ct);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, Anterior, ct);

        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "programaciones_consulta", ct)).Should().BeFalse();
        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "envios_consulta", ct)).Should().BeFalse();
        (await ApoyoMigraciones.EscalarAsync<long>(ConexionBase, "SELECT count(*) FROM iruc.consultas_guardadas", ct)).Should().Be(1);

        await using (var db = NuevoContexto())
            await ApoyoMigraciones.IrAAsync(db, null, ct);
        (await ApoyoMigraciones.ExisteTablaAsync(ConexionBase, "envios_consulta", ct)).Should().BeTrue();
    }
}
