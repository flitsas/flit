using Flit.Infrastructure.Persistence;
using Flit.Platform.Sdk;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15301 — tarifas del motor contra PostgreSQL y su registro en el API (contrato F4a §3.1, SF-9).
/// Uso de ejemplo: <c>ICotizacionTarifas.LeerAsync(consulta, ct)</c>. Año 2092 y tramo de 80 000 cc, solo de esta clase.
/// </summary>
public sealed class CotizacionTarifasTests : IClassFixture<CotizacionTarifasTests.Anfitrion>
{
    private const short Anio = 2092;
    private const short AnioSinCabecera = 2088;
    private const int Cilindraje = 80_050;

    private readonly Anfitrion _anfitrion;

    public CotizacionTarifasTests(Anfitrion anfitrion)
    {
        _anfitrion = anfitrion;
        anfitrion.Reiniciar();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Los hosts de toda la clase: <see cref="HostPorClase.Base"/> sin cambios, <see cref="HostPorClase.Factory"/> con
    /// proveedores de prueba y captura del SQL, y uno que no llega a arrancar.
    /// </summary>
    public sealed class Anfitrion : HostPorClase
    {
        private const string TiempoRunt = "Cotizacion:Tiempos:Runt";

        private readonly Lazy<Exception?> _arranqueInvalido;
        private readonly IConsultationProviderChainResolver _vehiculos = Substitute.For<IConsultationProviderChainResolver>();
        private readonly ITransitOfficeResolver _organismos = Substitute.For<ITransitOfficeResolver>();

        public Anfitrion() => _arranqueInvalido = new(() =>
        {
            using var host = Base.WithWebHostBuilder(b => b.UseSetting(TiempoRunt, "00:00:00"));
            return Record.Exception(() => host.Services);
        });

        /// <summary>Lo que pasa al arrancar el API con un tiempo inválido; se intenta una sola vez.</summary>
        public Exception? ArranqueInvalido => _arranqueInvalido.Value;

        internal CapturaSql Captura { get; } = new();

        internal void Reiniciar()
        {
            Captura.Reiniciar();
            Responder("CLASE SIN MAPEO", Guid.Empty);
        }

        /// <summary>La clase que dice el RUNT y el organismo que resulta de su nombre.</summary>
        internal void Responder(string clase, Guid organismo)
        {
            _vehiculos.ConsultAsync(default, null!, null, default).ReturnsForAnyArgs(new ConsultationResult(
                "kyverum_runt", "green", [new ConsultationCheck("soat", "SOAT", "ok", "prueba", null)],
                [new HydratedField("vehicle_class", clase, null), new HydratedField("transit_office_name", "x", null)]));
            _organismos.ResolveEnabledByNameAsync(default, null!, default).ReturnsForAnyArgs(new ResolvedTransitOffice(organismo, "1", "x", null));
        }

        /// <summary>
        /// Corre en el host compartido la misma validación que hace al arrancar, con otro tiempo del RUNT. Deja el valor por omisión.
        /// </summary>
        internal void ValidarComoAlArrancar(string tiempo)
        {
            var configuracion = Factory.Services.GetRequiredService<IConfiguration>();
            var leidas = Factory.Services.GetRequiredService<IOptionsMonitorCache<CotizacionOpciones>>();
            try
            {
                configuracion[TiempoRunt] = tiempo;
                leidas.Clear();
                Factory.Services.GetRequiredService<IStartupValidator>().Validate();
            }
            finally
            {
                configuracion[TiempoRunt] = new CotizacionTiempos().Runt.ToString();
                leidas.Clear();
            }
        }

        protected override WebApplicationFactory<Program> Configurar(WebApplicationFactory<Program> factory)
        {
            var multas = Substitute.For<IConsultationProvider>();
            multas.ConsultAsync(null!, default).ReturnsForAnyArgs(new ConsultationResult(
                "verifik_simit", "green", [new ConsultationCheck("multas", "Multas", "ok", "prueba", null)], []));
            var proveedores = Substitute.For<IConsultationProviderRegistry>();
            proveedores.Resolve(null!).ReturnsForAnyArgs(multas);
            var avaluos = Substitute.For<IAvaluoSugeridor>();
            avaluos.SugerirAsync(default, default, null!, default).ReturnsForAnyArgs(
                new SuggestedCommercialValue(null, null, [AvaluoResult.Ok("fasecolda", 50_000_000)]));
            return factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddScoped(_ => _vehiculos);
                s.AddScoped(_ => proveedores);
                s.AddScoped(_ => avaluos);
                s.AddScoped(_ => _organismos);
                s.ConfigureDbContext<FlitDbContext>(o => o.AddInterceptors(Captura));
            }));
        }
    }

    private static async Task<CotizacionTarifasLeidas> LeerAsync(
        WebApplicationFactory<Program> host, Escenario e, Func<CotizacionTarifasConsulta, CotizacionTarifasConsulta>? cambio = null)
    {
        using var scope = host.Services.CreateScope();
        var consulta = new CotizacionTarifasConsulta(e.Empresa, e.Tipo, Anio, e.OrganismoA, "Automóvil", Cilindraje);
        return await scope.ServiceProvider.GetRequiredService<ICotizacionTarifas>()
            .LeerAsync(cambio?.Invoke(consulta) ?? consulta, Ct);
    }

    [Fact]
    public async Task FilaCotizable_ConDesgloseMatrizMarcaYCobros_SoloDeEseOrganismoYAnio()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);

        var leidas = await LeerAsync(_anfitrion.Base, e);

        leidas.ClaseCanonicaId.Should().Be(e.Carro);
        var organismo = leidas.Organismo;
        organismo.Id.Should().Be(e.OrganismoA);
        organismo.AnioExiste.Should().BeTrue();
        organismo.CobraImpuestoOSemaforizacion.Should().BeTrue();
        organismo.Fila!.Id.Should().Be(e.FilaCarroA);
        organismo.Fila.TotalCop.Should().Be(350_000);
        organismo.Fila.PorRevisar.Should().BeTrue();
        organismo.Fila.Desglose.Should().Equal(
            new CotizacionConceptoOrganismo("Derechos del organismo", 300_000),
            new CotizacionConceptoOrganismo("Derechos RUNT", 0),
            new CotizacionConceptoOrganismo("Tarjeta de operación", 40_000));

        organismo.Matriz!.Clases.Select(c => c.Codigo).Should().Equal("CARRO", "MOTO");
        organismo.Matriz.Filas.SelectMany(f => f.Celdas.Select(c => (f.TipoTramiteId, c.ClaseId, c.TotalCop, c.Usada))).Should().BeEquivalentTo(
            [(e.Tipo, e.Carro, 350_000L, false), (e.Tipo, e.Moto, 120_000L, false), (e.OtroTipo, e.Carro, 90_000L, false)],
            "sin tipos inactivos, variantes, totales en cero, filas retiradas ni otros organismos o años");

        organismo.CobrosAdicionales.Should().Equal(
            new CotizacionCobroAdicional("Estampilla", "SI", "TRASPASO", e.Carro, "FIJO", 25_000, null),
            new CotizacionCobroAdicional("Paz y salvo", "POR_CONFIRMAR", "", null, "PORCENTAJE_AVALUO", null, 0.01m),
            new CotizacionCobroAdicional("Semáforos", "NO_APLICA", "", null, "FIJO", null, null));
    }

    [Fact]
    public async Task SinDato_LlegaAusenteYNuncaEnCero()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);

        var sinClase = await LeerAsync(_anfitrion.Base, e, c => c with { ClaseRunt = "CLASE SIN MAPEO" });
        sinClase.ClaseCanonicaId.Should().BeNull();
        sinClase.Organismo.Fila.Should().BeNull();
        sinClase.Organismo.Matriz!.Clases.Should().HaveCount(2);
        sinClase.Organismo.CobrosAdicionales.Should().HaveCount(2).And.OnlyContain(c => c.ClaseId == null);
        sinClase.Soat.Should().BeNull();
        sinClase.ServicioFlit!.ValorCop.Should().Be(80_000, "no depende de la clase");

        var sinOrganismo = await LeerAsync(_anfitrion.Base, e, c => c with { OrganismoId = null });
        sinOrganismo.Organismo.Should().BeEquivalentTo(new CotizacionOrganismo { Id = null, AnioExiste = true, Fila = null });
        sinOrganismo.ClaseCanonicaId.Should().Be(e.Carro);

        var sinAnio = await LeerAsync(_anfitrion.Base, e, c => c with { Anio = AnioSinCabecera });
        sinAnio.Organismo.AnioExiste.Should().BeFalse();
        sinAnio.Organismo.Fila.Should().BeNull();
        sinAnio.Organismo.Matriz.Should().BeNull();
        sinAnio.ServicioFlit.Should().BeNull();
        sinAnio.EstadoSoat.Should().Be(CotizacionSoatTarifaEstado.SinTarifa);

        var sinFila = await LeerAsync(_anfitrion.Base, e, c => c with { ClaseRunt = "REMOLQUE" });
        sinFila.Organismo.Fila.Should().BeNull();
        if (sinFila.ClaseCanonicaId is { } remolque)
            sinFila.Organismo.Matriz!.Clases.Should().Contain(c => c.Id == remolque, "la clase cotizada siempre está (EF-2)");
    }

    [Fact]
    public async Task TipoInactivo_NoTieneServicioNiFila_AunqueHayaMonto()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);

        var leidas = await LeerAsync(_anfitrion.Base, e, c => c with { TipoTramiteId = e.Inactivo });

        leidas.ServicioFlit.Should().BeNull();
        leidas.Organismo.Fila.Should().BeNull();
    }

    [Fact]
    public async Task ServicioFlit_EsDeEsaEmpresa_YLaHijaNoHeredaLaDelPadre()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);

        (await LeerAsync(_anfitrion.Base, e)).ServicioFlit.Should().Be(new CotizacionTarifa(80_000, e.TarifaServicio));
        (await LeerAsync(_anfitrion.Base, e, c => c with { TenantId = e.OtraEmpresa })).ServicioFlit!.ValorCop.Should().Be(0, "sin costo no es ausencia");
        (await LeerAsync(_anfitrion.Base, e, c => c with { TenantId = e.Hija })).ServicioFlit.Should().BeNull();
    }

    [Fact]
    public async Task Soat_DiceQueFalta()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);

        var conPrima = await LeerAsync(_anfitrion.Base, e);
        conPrima.EstadoSoat.Should().Be(CotizacionSoatTarifaEstado.Disponible);
        conPrima.Soat.Should().Be(new CotizacionTarifa(310_000, e.TarifaSoat));
        (await LeerAsync(_anfitrion.Base, e, c => c with { CilindrajeCc = null })).EstadoSoat.Should().Be(CotizacionSoatTarifaEstado.SinCilindraje);
        (await LeerAsync(_anfitrion.Base, e, c => c with { CilindrajeCc = 80_200 })).EstadoSoat.Should().Be(CotizacionSoatTarifaEstado.SinTramo);
        (await LeerAsync(_anfitrion.Base, e, c => c with { ClaseRunt = "MOTOCICLETA" })).EstadoSoat.Should().Be(CotizacionSoatTarifaEstado.SinTarifa);
    }

    [Fact]
    public async Task SoloLee_YNoTocaPersonaNatural()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);
        var host = _anfitrion.Factory;

        await LeerAsync(host, e);

        var propias = _anfitrion.Captura.Sql.Where(q => q.Contains("tariff", StringComparison.Ordinal) || q.Contains("transit_office", StringComparison.Ordinal)).ToList();
        propias.Should().NotBeEmpty().And.NotContain(q =>
            q.Contains("persona_natural", StringComparison.Ordinal) || q.Contains("INSERT ", StringComparison.Ordinal)
            || q.Contains("UPDATE ", StringComparison.Ordinal) || q.Contains("DELETE ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AC1_OtraClaseUOtroOrganismo_CambiaElValor()
    {
        await using var e = await Escenario.CrearAsync(_anfitrion.Base);

        (await OrganismoAsync(e, "AUTOMOVIL", e.OrganismoA)).ValorCop.Should().Be(350_000);
        (await OrganismoAsync(e, "MOTOCICLETA", e.OrganismoA)).ValorCop.Should().Be(120_000);
        var enOtro = await OrganismoAsync(e, "AUTOMOVIL", e.OrganismoB);
        enOtro.ValorCop.Should().Be(410_000);
        enOtro.Aviso.Should().BeNull();
    }

    /// <summary>El resolver registrado en el API, con tarifas reales y proveedores de prueba.</summary>
    private async Task<CotizacionRubro> OrganismoAsync(Escenario e, string clase, Guid organismo)
    {
        _anfitrion.Responder(clase, organismo);
        using var scope = _anfitrion.Factory.Services.CreateScope();
        var resultado = await scope.ServiceProvider.GetRequiredService<CotizacionInsumosResolver>().ResolverAsync(
            new CotizacionSolicitud
            {
                TenantId = e.Empresa,
                TramiteId = Guid.NewGuid(),
                TipoTramiteId = e.Tipo,
                Familia = ProcedureFamily.Traspaso,
                Placa = "ABC123",
                CriterioOrganismo = new CotizacionCriterioOrganismo(LoEligeElGestor: false, null),
                VentaCop = 40_000_000,
                Compradores = [new CotizacionDocumento("CC", "1")],
                Vendedores = [new CotizacionDocumento("CC", "2")],
            },
            new DateTimeOffset(Anio, 6, 1, 0, 0, 0, TimeSpan.Zero),
            Ct);

        resultado.Error.Should().BeNull();
        return CotizadorCompaniaCalculator.Calcular(resultado.Insumos!).Rubros[0];
    }

    [Fact]
    public void Opciones_PorOmision_NoAdmitenSimulados()
    {
        using var scope = _anfitrion.Base.Services.CreateScope();
        var opciones = scope.ServiceProvider.GetRequiredService<CotizacionOpciones>();

        opciones.PermitirSimulado.Should().BeFalse();
        opciones.Tiempos.Should().BeEquivalentTo(new CotizacionTiempos());
        CotizacionInsumosResolver.EmpresaPersonaNatural.Should().Be(PlatformTenants.PersonaNatural);
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:01")]
    [InlineData("00:01:00")]
    public void Opciones_ConUnTiempoInvalido_ElApiNoArranca(string tiempo)
    {
        const string motivo = "*Cotizacion:Tiempos*";
        _anfitrion.ArranqueInvalido.Should().BeOfType<OptionsValidationException>().Which.Message.Should().Match(motivo);

        var valida = () => _anfitrion.ValidarComoAlArrancar("00:00:30");
        var arrancar = () => _anfitrion.ValidarComoAlArrancar(tiempo);

        valida.Should().NotThrow();
        arrancar.Should().Throw<OptionsValidationException>().WithMessage(motivo);
    }

    private sealed class Escenario(SqlDirecto sql) : IAsyncDisposable
    {
        private const string Prefijo = "P15301_";
        private readonly string _sufijo = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        public Guid Empresa { get; } = Guid.NewGuid();
        public Guid OtraEmpresa { get; } = Guid.NewGuid();
        public Guid Hija { get; } = Guid.NewGuid();
        public Guid Tipo { get; } = Guid.NewGuid();
        public Guid OtroTipo { get; } = Guid.NewGuid();
        public Guid Inactivo { get; } = Guid.NewGuid();
        public Guid OrganismoA { get; } = Guid.NewGuid();
        public Guid OrganismoB { get; } = Guid.NewGuid();
        public Guid FilaCarroA { get; } = Guid.NewGuid();
        public Guid TarifaServicio { get; } = Guid.NewGuid();
        public Guid TarifaSoat { get; } = Guid.NewGuid();
        public Guid Carro { get; private set; }
        public Guid Moto { get; private set; }

        public static async Task<Escenario> CrearAsync(WebApplicationFactory<Program> factory)
        {
            var e = new Escenario(SqlDirecto.De(factory));
            e.Carro = await e.ClaseAsync("CARRO");
            e.Moto = await e.ClaseAsync("MOTO");
            await e.LimpiarTramosAsync();
            var tramo = Guid.NewGuid();
            await e.EjecutarAsync(
                $"""
                INSERT INTO admin.company_tariff_years (year) VALUES ({Anio}) ON CONFLICT (year) DO NOTHING;
                INSERT INTO identity.tenants (id, legal_name, tax_id, tenant_type, is_active, is_group_parent, created_at) VALUES
                    ('{e.Empresa}', 'Gestora 15301', 'A{e._sufijo}', 'CONCESION', true, true, now()),
                    ('{e.OtraEmpresa}', 'Otra 15301', 'B{e._sufijo}', 'RENTING', true, false, now());
                INSERT INTO identity.tenants (id, legal_name, tax_id, tenant_type, is_active, parent_tenant_id, created_at) VALUES
                    ('{e.Hija}', 'Hija 15301', 'C{e._sufijo}', 'RENTING', true, '{e.Empresa}', now());
                INSERT INTO tramites.procedure_types (id, code, name, family, is_active) VALUES
                    ('{e.Tipo}', 'T1_{e._sufijo}', 'Tipo 1 15301', 'TRASPASO', true),
                    ('{e.OtroTipo}', 'T2_{e._sufijo}', 'Tipo 2 15301', 'OTROS', true),
                    ('{e.Inactivo}', 'T3_{e._sufijo}', 'Tipo 3 15301', 'OTROS', false);
                INSERT INTO catalogs.transit_offices (id, code, name, department_code, city_code, city_name, department_name) VALUES
                    ('{e.OrganismoA}', 'A{e._sufijo}', 'Organismo A 15301', '99', '999', 'x', 'x'),
                    ('{e.OrganismoB}', 'B{e._sufijo}', 'Organismo B 15301', '99', '999', 'x', 'x');
                INSERT INTO admin.transit_office_year_settings (tariff_year, transit_office_id, charges_tax_or_semaforizacion)
                    VALUES ({Anio}, '{e.OrganismoA}', true);
                INSERT INTO admin.transit_office_tariff_rows (id, tariff_year, transit_office_id, template_procedure_code, variant,
                    vehicle_tariff_class_id, flit_type_raw, procedure_type_id, organism_rights_cop, runt_rights_cop, operation_card_cop,
                    total_cop, control_status, is_current) VALUES
                    ('{e.FilaCarroA}', {Anio}, '{e.OrganismoA}', 'BLINDAJE', '', '{e.Carro}', 'T', '{e.Tipo}', 300000, 0, 40000, 350000, 'REVISAR', true),
                    (uuidv7(), {Anio}, '{e.OrganismoA}', 'BLINDAJE', '', '{e.Moto}', 'T', '{e.Tipo}', NULL, NULL, NULL, 120000, 'SIN DESGLOSE', true),
                    (uuidv7(), {Anio}, '{e.OrganismoA}', 'BLINDAJE', 'Eléctrico', '{e.Carro}', 'T', '{e.Tipo}', NULL, NULL, NULL, 1, 'OK', true),
                    (uuidv7(), {Anio}, '{e.OrganismoA}', 'BLINDAJE', '', '{e.Carro}', 'T', '{e.Tipo}', NULL, NULL, NULL, 2, 'OK', false),
                    (uuidv7(), {Anio}, '{e.OrganismoA}', 'CAMBIO_COLOR', '', '{e.Carro}', 'T', '{e.OtroTipo}', NULL, NULL, NULL, 90000, 'OK', true),
                    (uuidv7(), {Anio}, '{e.OrganismoA}', 'CAMBIO_COLOR', '', '{e.Moto}', 'T', '{e.OtroTipo}', NULL, NULL, NULL, 0, 'TOTAL EN CERO', true),
                    (uuidv7(), {Anio}, '{e.OrganismoA}', 'CAMBIO_MOTOR', '', '{e.Carro}', 'T', '{e.Inactivo}', NULL, NULL, NULL, 70000, 'OK', true),
                    (uuidv7(), {Anio}, '{e.OrganismoB}', 'BLINDAJE', '', '{e.Carro}', 'T', '{e.Tipo}', NULL, NULL, NULL, 410000, 'OK', true);
                INSERT INTO admin.transit_office_additional_charges (tariff_year, transit_office_id, concept, concept_normalized, applies,
                    procedures_text, vehicle_tariff_class_id, value_type, amount_cop, rate, observation, is_current) VALUES
                    ({Anio}, '{e.OrganismoA}', 'Paz y salvo', 'PAZ Y SALVO', 'POR_CONFIRMAR', '', NULL, 'PORCENTAJE_AVALUO', NULL, 0.01, 'no sale', true),
                    ({Anio}, '{e.OrganismoA}', 'Semáforos', 'SEMAFOROS', 'NO_APLICA', '', NULL, 'FIJO', NULL, NULL, NULL, true),
                    ({Anio}, '{e.OrganismoA}', 'Estampilla', 'ESTAMPILLA', 'SI', 'TRASPASO', '{e.Carro}', 'FIJO', 25000, NULL, NULL, true),
                    ({Anio}, '{e.OrganismoA}', 'De motos', 'DE MOTOS', 'SI', '', '{e.Moto}', 'FIJO', 1, NULL, NULL, true),
                    ({Anio}, '{e.OrganismoA}', 'Retirado', 'RETIRADO', 'SI', '', NULL, 'FIJO', 1, NULL, NULL, false),
                    ({Anio}, '{e.OrganismoB}', 'De otro', 'DE OTRO', 'SI', '', NULL, 'FIJO', 1, NULL, NULL, true);
                INSERT INTO admin.company_flit_service_tariffs (id, tenant_id, tariff_year, procedure_type_id, amount_cop) VALUES
                    ('{e.TarifaServicio}', '{e.Empresa}', {Anio}, '{e.Tipo}', 80000),
                    (uuidv7(), '{e.Empresa}', {Anio}, '{e.Inactivo}', 90000),
                    (uuidv7(), '{e.OtraEmpresa}', {Anio}, '{e.Tipo}', 0);
                INSERT INTO catalogs.soat_displacement_bands (id, code, name, min_cc, max_cc) VALUES ('{tramo}', '{Prefijo}{e._sufijo}', 'x', 80000, 80100);
                INSERT INTO admin.soat_renewal_tariffs (id, tariff_year, vehicle_tariff_class_id, soat_displacement_band_id, amount_cop)
                    VALUES ('{e.TarifaSoat}', {Anio}, '{e.Carro}', '{tramo}', 310000);
                """);
            return e;
        }

        private async Task<Guid> ClaseAsync(string codigo) =>
            await sql.EscalarAsync<Guid>($"SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = '{codigo}'", Ct);

        private Task EjecutarAsync(string texto) => sql.EjecutarAsync(texto, CancellationToken.None);

        /// <summary>Los tramos son globales: un resto de una corrida cortada chocaría con el siguiente.</summary>
        private Task LimpiarTramosAsync() => EjecutarAsync(
            $"""
            DELETE FROM admin.soat_renewal_tariffs WHERE soat_displacement_band_id IN
                (SELECT id FROM catalogs.soat_displacement_bands WHERE code LIKE '{Prefijo}%');
            DELETE FROM catalogs.soat_displacement_bands WHERE code LIKE '{Prefijo}%';
            """);

        public async ValueTask DisposeAsync()
        {
            await LimpiarTramosAsync();
            await EjecutarAsync(
                $"""
                DELETE FROM admin.company_flit_service_tariffs WHERE tenant_id IN ('{Empresa}', '{OtraEmpresa}', '{Hija}');
                DELETE FROM admin.transit_office_additional_charges WHERE transit_office_id IN ('{OrganismoA}', '{OrganismoB}');
                DELETE FROM admin.transit_office_tariff_rows WHERE transit_office_id IN ('{OrganismoA}', '{OrganismoB}');
                DELETE FROM admin.transit_office_year_settings WHERE transit_office_id IN ('{OrganismoA}', '{OrganismoB}');
                DELETE FROM catalogs.transit_offices WHERE id IN ('{OrganismoA}', '{OrganismoB}');
                DELETE FROM tramites.procedure_types WHERE id IN ('{Tipo}', '{OtroTipo}', '{Inactivo}');
                DELETE FROM identity.tenants WHERE id = '{Hija}';
                DELETE FROM identity.tenants WHERE id IN ('{Empresa}', '{OtraEmpresa}');
                DELETE FROM admin.company_tariff_years WHERE year = {Anio};
                """);
        }
    }
}
