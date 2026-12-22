using System.Collections.Concurrent;
using System.Security.Claims;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>Arreglos de la revisión del commit 11157f5c7: envío programado sin dinero por defecto, rol admin_iruc, topes y hora de Colombia.</summary>
public sealed class RevisionInicioTests : BaseEnvios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Lunes = new(2026, 12, 7, 13, 0, 0, TimeSpan.Zero);

    private static Alcance AdminA => new(false, Semilla.ClienteA, "admin-a") { EsAdminCompania = true };

    private sealed class EmisorFalso : IEmisorConsultas
    {
        public ConcurrentQueue<CorreoConsulta> Enviados { get; } = new();

        public void Enviar(CorreoConsulta correo) => Enviados.Enqueue(correo);
    }

    // ---------- I-3: IncluyeDinero ----------

    private async Task DespacharAsync(EmisorFalso emisor, DateTimeOffset instante)
    {
        Reloj.Avanzar(instante - Reloj.GetUtcNow());
        await using var db = NuevoContexto();
        await new DespachadorEnviosHandler(new ColaEnvios(db), Armador(db), emisor, Reloj, Semilla.Log<DespachadorEnviosHandler>()).DespacharAsync(20, Ct);
    }

    private async Task ProgramarAsync(Alcance quien)
    {
        var id = await GuardarConsultaAsync(quien, "Con valor", null, "placa", "valorCobrado");
        (await ProgramandoAsync(h => h.GuardarAsync(quien, id.ToString(), Semanal(), Ct))).Errores.Should().BeEmpty();
    }

    [Fact]
    public async Task EnvioProgramado_SoloLlevaDineroSiQuienLoProgramoLoVeia_YUnaFilaAnteriorNo()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        await ProgramarAsync(AdminA);
        (await ApoyoMigraciones.EscalarAsync<bool>(ConexionBase, "SELECT incluye_dinero FROM iruc.programaciones_consulta", Ct)).Should().BeTrue();
        var emisor = new EmisorFalso();

        await DespacharAsync(emisor, Lunes);
        // Como una fila anterior a la columna: el valor por defecto cierra el paso.
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, "UPDATE iruc.programaciones_consulta SET incluye_dinero = false", Ct);
        await DespacharAsync(emisor, Lunes.AddDays(7));

        var correos = emisor.Enviados.ToList();
        correos.Should().HaveCount(2);
        correos[0].Html.Should().Contain("Valor cobrado").And.Contain("Total cobrado");
        correos[1].Html.Should().NotContain("Valor cobrado").And.NotContain("Total cobrado");
    }

    [Fact]
    public async Task EnvioProgramado_DeQuienNoVeDinero_QuedaEnFalso_YElAlcanceSinDatoCuentaComoFalso()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        var id = await GuardarConsultaAsync(Ana, "Mis placas", null, "placa");
        await ProgramandoAsync(h => h.GuardarAsync(Ana, id.ToString(), Semanal(), Ct));
        (await ApoyoMigraciones.EscalarAsync<bool>(ConexionBase, "SELECT incluye_dinero FROM iruc.programaciones_consulta", Ct)).Should().BeFalse();

        // Un alcance sin VeDinero (nulo) nunca arma columnas ni totales en dinero, aunque la consulta guardada los pida.
        var admin = await GuardarConsultaAsync(AdminA, "Con valor", null, "placa", "valorCobrado");
        await using var db = NuevoContexto();
        var consulta = await db.ConsultasGuardadas.AsNoTracking().FirstAsync(c => c.Id == admin, Ct);
        var correo = await Armador(db).ArmarAsync(consulta, new AlcanceEnvio(false, Semilla.ClienteA), "Asunto", null, Ct);
        correo.Html.Should().NotContain("Valor cobrado").And.NotContain("Total cobrado");
    }

    // ---------- I-2: admin_iruc ----------

    private static ClaimsPrincipal Token(string sub, params (string Tipo, string Valor)[] roles) =>
        new(new ClaimsIdentity(
            [new Claim("sub", sub), new Claim("tenant_id", Semilla.ClienteA.ToString()), .. roles.Select(r => new Claim(r.Tipo, r.Valor))], "test"));

    [Theory]
    [InlineData("usuario-1", "role_code", "admin_iruc", true)]
    [InlineData("usuario-1", "role", "ADMIN_IRUC", true)]
    [InlineData("usuario-1", "role_code", "AdminCompany", true)]
    [InlineData("usuario-1", "role", "adminCOMPANY", true)]
    [InlineData("usuario-1", "role_code", "operador", false)]
    [InlineData("svc-core-api", "role_code", "admin_iruc", false)]
    [InlineData("svc-core-api", "role", "AdminCompany", false)]
    public void Alcance_AdminDeCompania_AceptaAdminIrucYAdminCompany_PeroNuncaUnServicio(string sub, string claim, string rol, bool esperado)
    {
        var a = Alcance.De(Token(sub, (claim, rol)));

        a.EsAdminCompania.Should().Be(esperado);
        a.VeDinero.Should().Be(esperado);
    }

    [Fact]
    public void Alcance_ConAmbosRoles_YSinNinguno()
    {
        Alcance.De(Token("u", ("role_code", "admin_iruc"), ("role", "AdminCompany"))).EsAdminCompania.Should().BeTrue();
        Alcance.De(Token("u")).EsAdminCompania.Should().BeFalse();
    }

    // ---------- M-2: por usuario con más de 1000 ----------

    [Fact]
    public async Task PorUsuario_ConMasDeMilUsuarios_DevuelveMil_PeroLosTotalesSumanTodos_YAvisaTruncado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 50);
        await ConsultarAsync(Semilla.ClienteA, "A-1", "web", "ana");
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """
            INSERT INTO iruc.usage_records (id, tenant_id, service_id, enablement_id, cycle, user_id, user_name, origin, status, charged_amount, unit_cost, occurred_at)
            SELECT gen_random_uuid(), tenant_id, service_id, enablement_id, cycle, 'usuario-' || g, '', origin, 1, 900, 500, occurred_at
            FROM iruc.usage_records CROSS JOIN generate_series(1, 1100) g
            """, Ct);
        await using var db = NuevoContexto();
        var reportes = new ReportesHandler(new ConsumosRepositorio(db), Reloj);

        var admin = await reportes.PorUsuarioAsync(AdminA, null, Semilla.T0, Semilla.T0.AddDays(5), Ct);
        var superAdmin = await reportes.PorUsuarioAsync(SuperAdmin(), null, Semilla.T0, Semilla.T0.AddDays(5), Ct);
        var superConTenant = await reportes.PorUsuarioAsync(SuperAdmin(), Semilla.ClienteA, Semilla.T0, Semilla.T0.AddDays(5), Ct);

        foreach (var r in new[] { admin, superAdmin, superConTenant })
        {
            r.Estado.Should().Be(EstadoOperacion.Ok);
            r.Valor!.Filas.Should().HaveCount(1000);
            r.Valor.Truncado.Should().BeTrue();
            r.Valor.Totales.Should().Be(new TotalesPorUsuario(1101, 1101, 0, 1101 * 900m));
        }
    }

    [Fact]
    public async Task PorUsuario_ConMilUsuariosExactos_NoSeMarcaTruncado()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 50);
        await ConsultarAsync(Semilla.ClienteA, "A-1", "web", "ana");
        await ApoyoMigraciones.EjecutarAsync(ConexionBase, """
            INSERT INTO iruc.usage_records (id, tenant_id, service_id, enablement_id, cycle, user_id, user_name, origin, status, charged_amount, unit_cost, occurred_at)
            SELECT gen_random_uuid(), tenant_id, service_id, enablement_id, cycle, 'usuario-' || g, '', origin, 1, 900, 500, occurred_at
            FROM iruc.usage_records CROSS JOIN generate_series(1, 999) g
            """, Ct);
        await using var db = NuevoContexto();

        var r = await new ReportesHandler(new ConsumosRepositorio(db), Reloj).PorUsuarioAsync(AdminA, null, Semilla.T0, Semilla.T0.AddDays(5), Ct);

        r.Valor!.Filas.Should().HaveCount(1000);
        r.Valor.Truncado.Should().BeFalse();
        r.Valor.Totales.Consultas.Should().Be(1000);
    }

    // ---------- M-3 y M-4: Mi cupo ----------

    private MiCupoHandler MiCupo(IrucDb db) =>
        new(new CatalogoRepositorio(db), new HabilitacionesRepositorio(db), new ConsumosRepositorio(db), Contador, Reloj, Semilla.Log<MiCupoHandler>());

    [Fact]
    public async Task MiCupo_UsaElDiaDeColombia_EntreLas7pmYLaMedianoche()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarServicioAsync();
        await using (var db = NuevoContexto())
            (await Habilitaciones(db).HabilitarAsync(new HabilitarSolicitud
            {
                TenantId = Semilla.ClienteA, NombreCliente = "Cliente Uno SAS", Servicio = Semilla.Servicio, Precio = 900m, Cupo = 10,
                Inicio = new DateOnly(2026, 12, 1), Fin = new DateOnly(2026, 12, 11),
            }, "admin-1", Ct)).Estado.Should().Be(EstadoOperacion.Ok);
        // 20:30 del 11 de diciembre en Colombia = 01:30 UTC del 12: en UTC ya habría vencido.
        Reloj.Avanzar(new DateTimeOffset(2026, 12, 12, 1, 30, 0, TimeSpan.Zero) - Reloj.GetUtcNow());
        await using var db2 = NuevoContexto();

        var tarde = (await MiCupo(db2).ObtenerAsync(AdminA, null, Ct)).Valor!.Servicios.Single();
        var lista = (await Habilitaciones(db2).ListarAsync(Semilla.ClienteA, false, 1, 50, Ct)).Single();
        Reloj.Avanzar(TimeSpan.FromHours(4)); // 00:30 del 12 en Colombia: ya venció
        var manana = (await MiCupo(db2).ObtenerAsync(AdminA, null, Ct)).Valor!.Servicios.Single();

        (tarde.DiasParaVencer, tarde.Estado).Should().Be((0, "Activa"));
        lista.DiasParaVencer.Should().Be(0);
        (manana.DiasParaVencer, manana.Estado).Should().Be((null, "Vencida"));
    }

    [Fact]
    public async Task MiCupo_ConMasDeCienServicios_ListaTodos()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await using (var db = NuevoContexto())
        {
            for (var i = 0; i < 105; i++)
            {
                var (servicioId, _) = await Semilla.ServicioAsync(db, $"SERV-{i:000}", precioBase: null);
                db.Habilitaciones.Add(Habilitacion.Crear(Semilla.ClienteA, "Cliente Uno SAS", servicioId, 900m, 10, new DateOnly(2026, 12, 1), null, null, "admin", Semilla.T0));
            }

            await db.SaveChangesAsync(Ct);
        }

        await using var db2 = NuevoContexto();
        var r = await MiCupo(db2).ObtenerAsync(AdminA, null, Ct);

        r.Valor!.Servicios.Should().HaveCount(105);
        r.Valor.Servicios.Select(s => s.ServicioCodigo).Distinct().Should().HaveCount(105);
    }
}
