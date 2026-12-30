using System.Diagnostics;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15298 — DDL 231 (tramos y primas SOAT, servicio FLIT, snapshot de la cotización y su congelado) contra
/// PostgreSQL real, en una base efímera por prueba. La auditoría real se comprueba al migrar una base completa.
/// </summary>
public sealed class SoatServicioYSnapshotSchemaTests
{
    private const string Migracion230 = BaseEfimera.Migracion230;
    private const string Migracion231 = BaseEfimera.Migracion231;
    private const long Maximo = 999_999_999_999;
    private const string Quotes = "tramites.procedure_instance_quotes";
    private const string Lines = "tramites.procedure_instance_quote_lines";
    private const string Fines = "tramites.procedure_instance_quote_fines";

    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Tramite = Guid.NewGuid();
    private static readonly Guid Quote = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Tramos SOAT ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tramos_NoSeTraslapanEntreActivos_YSiEntreInactivosORetirados()
    {
        await using var b = await CrearAsync();
        const string traslape = "ex_soat_displacement_bands_overlap";

        await b.SqlAsync(Tramo("A", 0, 100));
        await b.SqlAsync(Tramo("B", 101, 200));
        await b.SqlAsync(Tramo("C", 201, null));
        await b.RechazaAsync(Tramo("D", 200, 200), traslape);
        await b.RechazaAsync(Tramo("D", 5000, 6000), traslape);

        await b.SqlAsync(Tramo("D", 50, 150, activo: false));
        await b.SqlAsync("UPDATE catalogs.soat_displacement_bands SET deleted_at = now() WHERE code = 'B'");
        await b.SqlAsync(Tramo("E", 101, 200));
        await b.RechazaAsync("UPDATE catalogs.soat_displacement_bands SET is_active = true WHERE code = 'D'", traslape);
    }

    [Fact]
    public async Task Tramos_CilindrajeMaximo_RowVersionYAuditoria()
    {
        await using var b = await CrearAsync();
        const string maximo = "ck_soat_displacement_bands_max";

        await b.RechazaAsync(Tramo("A", 0, 100_000), maximo);
        await b.RechazaAsync(Tramo("A", 100_000, null), maximo);
        await b.SqlAsync(Tramo("A", 0, 99_999));
        await b.SqlAsync("UPDATE catalogs.soat_displacement_bands SET name = 'x'");
        (await b.EscalarAsync<long>("SELECT row_version FROM catalogs.soat_displacement_bands")).Should().Be(1);
        (await TriggersAsync(b, "catalogs.soat_displacement_bands")).Should().BeEquivalentTo(
            "tr_soat_displacement_bands_row_version", "tr_soat_displacement_bands_audit");
    }

    // ── Primas SOAT y servicio FLIT ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task PrimaSoat_UnaVigentePorCelda_YSePuedeRecargarTrasElBorradoLogico()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Tramo("A", 0, 100));

        await b.SqlAsync(Prima(b, 1));
        await b.RechazaAsync(Prima(b, 2), "uq_soat_renewal_tariffs_current");
        for (var i = 0; i < 2; i++)
        {
            await b.SqlAsync($"UPDATE admin.soat_renewal_tariffs SET deleted_at = now(), deleted_by = '{Guid.NewGuid()}' WHERE deleted_at IS NULL");
            await b.SqlAsync(Prima(b, Maximo));
        }

        (await b.EscalarAsync<long>("SELECT count(*) FROM admin.soat_renewal_tariffs")).Should().Be(3);
    }

    [Fact]
    public async Task ImportesDeTarifa_PrimaDesdeUno_ServicioDesdeCero_YElMismoMaximo()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Tramo("A", 0, 100));

        foreach (var invalido in new[] { -1, 0, Maximo + 1 })
            await b.RechazaAsync(Prima(b, invalido), "ck_soat_renewal_tariffs_amount");
        foreach (var invalido in new[] { -1, Maximo + 1 })
            await b.RechazaAsync(Servicio(b, invalido), "ck_company_flit_service_tariffs_amount");
        await b.SqlAsync(Servicio(b, 0));
        await b.SqlAsync($"UPDATE admin.company_flit_service_tariffs SET amount_cop = {Maximo}");
    }

    // ── Snapshot ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cotizacion_AnioSinCabecera_SeGuarda_YFueraDe2020A2100No()
    {
        await using var b = await CrearAsync();

        await b.SqlAsync(Cotizacion(anio: 2050));
        await b.RechazaAsync($"UPDATE {Quotes} SET tariff_year = 2019", "ck_procedure_instance_quotes_year");
        await b.RechazaAsync($"UPDATE {Quotes} SET tariff_year = 2101", "ck_procedure_instance_quotes_year");
        await b.RechazaAsync(Cotizacion(Guid.NewGuid()), "uq_procedure_instance_quotes_current");
    }

    [Fact]
    public async Task C5_MaximosDeLaCotizacion_SusLineasYComparendos()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.SqlAsync(Linea("organism", $"{Maximo}"));
        await b.SqlAsync(Comparendo($"{Maximo}"));

        foreach (var columna in new[] { "total_cop", "organism_amount_cop", "appraisal_cop", "sale_cop" })
        {
            await b.SqlAsync($"UPDATE {Quotes} SET {columna} = {Maximo}");
            await b.RechazaAsync($"UPDATE {Quotes} SET {columna} = {Maximo + 1}", "ck_procedure_instance_quotes_max");
        }

        await b.RechazaAsync($"UPDATE {Lines} SET amount_cop = {Maximo + 1}", "ck_procedure_instance_quote_lines_max");
        await b.RechazaAsync($"UPDATE {Fines} SET amount_cop = {Maximo + 1}", "ck_procedure_instance_quote_fines_max");
    }

    [Fact]
    public async Task Lineas_ElMotivoAcompanaAlEstado_YHayUnaPorRubro()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        const string estado = "ck_procedure_instance_quote_lines_status_amount";

        await b.RechazaAsync(Linea("soat", "1", motivo: "'x'"), estado);
        await b.RechazaAsync(Linea("soat", "NULL"), estado);
        foreach (var noCalculado in new[] { "unavailable", "not_applicable" })
        {
            await b.RechazaAsync(Linea("soat", "NULL", noCalculado), estado);
            await b.RechazaAsync(Linea("soat", "0", noCalculado, "'x'"), estado);
        }

        await b.SqlAsync(Linea("soat", "NULL", "unavailable", "'soat_sin_tarifa'"));
        await b.SqlAsync(Linea("fines", "0"));
        await b.RechazaAsync(Linea("fines", "0"), "uq_procedure_instance_quote_lines_concept");
    }

    [Fact]
    public async Task Lineas_ElDetalleEsUnObjetoDeHasta256KiB()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.SqlAsync(Linea("organism", "0"));
        const string detalle = "ck_procedure_instance_quote_lines_detail";
        string Con(string valor) => $"UPDATE {Lines} SET detail = {valor}";
        string DeBytes(int n) => Con($$"""jsonb_build_object('a', repeat('x', {{n}} - octet_length('{"a": ""}')))""");

        (await b.EscalarAsync<string>($"SELECT detail::text FROM {Lines}")).Should().Be("{}");
        await b.RechazaAsync(Con("'[]'"), detalle);
        await b.RechazaAsync(Con("'null'"), detalle);
        await b.SqlAsync(DeBytes(262_144));
        await b.RechazaAsync(DeBytes(262_145), detalle);
    }

    [Fact]
    public async Task Comparendos_SinValorSeGuardanSinValor_NuncaEnCero()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());

        await b.SqlAsync(Comparendo("NULL"));
        await b.RechazaAsync(Comparendo("-1"), "ck_procedure_instance_quote_fines_amount");

        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Fines} WHERE amount_cop IS NULL")).Should().Be(1);
    }

    [Theory]
    [InlineData("document_type", "CC")]
    [InlineData("document_number", "123")]
    public async Task Comparendos_NoGuardanElDocumento(string columna, string valor)
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.SqlAsync(Comparendo("0"));

        await b.RechazaAsync($"UPDATE {Fines} SET {columna} = '{valor}'", "ck_procedure_instance_quote_fines_sin_documento");
    }

    [Fact]
    public async Task RlsVigenteEnLasCincoTablas_YComparendosSinAuditoria()
    {
        await using var b = await CrearAsync();

        (await b.ListaAsync(
            """
            SELECT c.relname::text FROM pg_policy p JOIN pg_class c ON c.oid = p.polrelid
            WHERE p.polname = 'tenant_isolation' AND c.relrowsecurity
            """)).Should().BeEquivalentTo(
            "company_flit_service_tariffs", "procedure_instance_quotes", "procedure_instance_quote_lines",
            "procedure_instance_quote_fines", "procedure_instance_quote_reconciliations");
        (await TriggersAsync(b, Fines)).Should().Equal("tr_procedure_instance_quote_fines_row_version");
    }

    [Fact]
    public async Task S1_BorrarElTramite_BorraCotizacionYConciliacion()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.SqlAsync(Linea("organism", "0"));
        await b.SqlAsync(Comparendo("0"));
        await b.SqlAsync(
            $"""
            INSERT INTO tramites.procedure_instance_quote_reconciliations (tenant_id, procedure_instance_id, quote_id, invoice_amount_cop)
            VALUES ('{Tenant}', '{Tramite}', '{Quote}', 1)
            """);

        await b.RechazaAsync($"DELETE FROM {Quotes}", "fk_procedure_instance_quote_reconciliations_quotes");
        await b.SqlAsync($"DELETE FROM tramites.procedure_instances WHERE id = '{Tramite}'");

        (await b.EscalarAsync<long>(
            $"""
            SELECT (SELECT count(*) FROM {Quotes}) + (SELECT count(*) FROM {Lines}) + (SELECT count(*) FROM {Fines})
                + (SELECT count(*) FROM tramites.procedure_instance_quote_reconciliations)
            """)).Should().Be(0);
    }

    // ── Congelado ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Congelado_AlSalirDeBorrador_YSeDescongelaAlVolver()
    {
        await using var b = await CrearAsync();
        var vieja = Guid.NewGuid();
        await b.SqlAsync(Cotizacion(vieja, vigente: false));
        await b.SqlAsync(Cotizacion());

        (await CongeladaAsync(b)).Should().BeNull();
        await b.SqlAsync($"UPDATE tramites.procedure_instances SET status = 'borrador' WHERE id = '{Tramite}'");
        (await CongeladaAsync(b)).Should().BeNull();

        await EstadoAsync(b, "preparado");
        var congelada = await CongeladaAsync(b);
        congelada.Should().NotBeNull();
        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Quotes} WHERE id = '{Quote}' AND updated_at = frozen_at")).Should().Be(1);

        await EstadoAsync(b, "rechazado");
        (await CongeladaAsync(b)).Should().Be(congelada, "entre estados que no son borrador no cambia");

        await EstadoAsync(b, "borrador");
        (await CongeladaAsync(b)).Should().BeNull("se puede volver a cotizar");
        (await b.EscalarAsync<long>($"SELECT row_version FROM {Quotes} WHERE id = '{vieja}'")).Should().Be(0, "el historial no se toca");
    }

    [Fact]
    public async Task Congelado_UnSearchPathTrampaNoLoAltera()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.SqlAsync(
            """
            CREATE SCHEMA trampa;
            CREATE FUNCTION trampa.now() RETURNS timestamptz LANGUAGE sql AS 'SELECT timestamptz ''2000-01-01 00:00:00+00''';
            CREATE TABLE trampa.procedure_instance_quotes (id uuid);
            SET search_path = trampa, pg_catalog;
            """);
        (await b.EscalarAsync<bool>("SELECT now() < timestamptz '2001-01-01 00:00:00+00'")).Should().BeTrue("la trampa está activa en la sesión");

        await EstadoAsync(b, "preparado");

        (await b.EscalarAsync<bool>($"SELECT frozen_at > timestamptz '2020-01-01 00:00:00+00' FROM {Quotes}")).Should().BeTrue();
        (await b.EscalarAsync<string>(
            "SELECT prosecdef::text || ' ' || array_to_string(proconfig, ';') FROM pg_proc WHERE proname = 'trg_freeze_procedure_instance_quote'"))
            .Should().Be("false search_path=pg_catalog, pg_temp");
    }

    [Fact]
    public async Task Congelado_AlSubirDespuesDeBajar_AlcanzaLosCambiosDeEstadoIntermedios()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.RevertirAsync(Migracion231);
        await EstadoAsync(b, "preparado");
        await b.AplicarAsync(Migracion231);
        (await CongeladaAsync(b)).Should().NotBeNull("salió de borrador mientras no había disparador");

        await b.RevertirAsync(Migracion231);
        await EstadoAsync(b, "borrador");
        await b.AplicarAsync(Migracion231);
        (await CongeladaAsync(b)).Should().BeNull("volvió a borrador mientras no había disparador");
    }

    [Fact]
    public async Task Congelado_ElComentarioAclaraQueNoRegistraQuien()
    {
        await using var b = await CrearAsync();

        (await b.EscalarAsync<string>(
            $"""
            SELECT col_description(attrelid, attnum) FROM pg_attribute
            WHERE attrelid = '{Quotes}'::regclass AND attname = 'frozen_at'
            """)).Should().Contain("updated_by");
    }

    [Fact]
    public async Task CrearElDisparadorDelTramite_NoEsperaMasDeCincoSegundos()
    {
        await using var b = await CrearAsync();

        (await b.ValorTrasAplicarAsync(Migracion231, "SHOW lock_timeout")).Should().Be("5s");
        (await b.EscalarAsync<string>("SHOW lock_timeout")).Should().Be("0", "el tope no sale de la migración");

        await using var otra = await b.OtraSesionAsync(Ct);
        await using var tx = await otra.BeginTransactionAsync(Ct);
        await using (var leer = new NpgsqlCommand("LOCK TABLE tramites.procedure_instances IN ACCESS SHARE MODE", otra, tx))
            await leer.ExecuteNonQueryAsync(Ct);
        var espera = Stopwatch.StartNew();
        var aplicar = () => b.AplicarAsync(Migracion231);
        (await aplicar.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.LockNotAvailable);
        espera.Elapsed.Should().BeCloseTo(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(4));
    }

    // ── Ciclo de la migración y modelo EF ───────────────────────────────────────────────────────

    [Fact]
    public async Task AplicarDosVeces_NoFalla_NiCambiaElEsquemaNiLosDatos()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Cotizacion());
        await b.SqlAsync(Linea("soat", "NULL", "unavailable", "'soat_sin_tarifa'"));
        var antes = await b.EsquemaAsync();

        await b.AplicarAsync(Migracion231);

        (await b.EsquemaAsync()).Should().Equal(antes);
        (await b.EscalarAsync<string>($"SELECT reason_code FROM {Lines}")).Should().Be("soat_sin_tarifa");
    }

    [Fact]
    public async Task Down_ConDatos_DejaElEsquemaDel230_YPermiteVolverASubir()
    {
        await using var b = await BaseEfimera.CrearAsync(Migracion230, Ct);
        await SembrarAsync(b);
        var esquema230 = await b.EsquemaAsync();
        await b.AplicarAsync(Migracion231);
        var esquema231 = await b.EsquemaAsync();
        await b.SqlAsync(Tramo("A", 0, 100));
        await b.SqlAsync(Prima(b, 1));
        await b.SqlAsync("UPDATE admin.soat_renewal_tariffs SET deleted_at = now()");
        await b.SqlAsync(Prima(b, 2));
        await b.SqlAsync(Cotizacion(anio: 2050));
        await b.SqlAsync(Linea("organism", "0"));
        await b.SqlAsync(Comparendo("NULL"));
        await b.SqlAsync(Comparendo("7"));

        await b.RevertirAsync(Migracion231);

        (await b.EsquemaAsync()).Should().Equal(esquema230);
        (await b.EscalarAsync<long>("SELECT sum(amount_cop)::bigint FROM admin.soat_renewal_tariffs")).Should().Be(2, "solo queda la prima vigente");
        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Quotes}")).Should().Be(1, "la cotización se conserva");
        (await b.EscalarAsync<long>($"SELECT sum(amount_cop)::bigint FROM {Fines}")).Should().Be(7, "el DDL 229 no admite comparendos sin valor");

        await b.AplicarAsync(Migracion231);
        (await b.EsquemaAsync()).Should().Equal(esquema231);
    }

    [Theory]
    [InlineData("catalogs", "soat_displacement_bands")]
    [InlineData("admin", "soat_renewal_tariffs")]
    [InlineData("admin", "company_flit_service_tariffs")]
    [InlineData("tramites", "procedure_instance_quotes")]
    [InlineData("tramites", "procedure_instance_quote_lines")]
    [InlineData("tramites", "procedure_instance_quote_fines")]
    public async Task ElModeloEf_YElSnapshot_CoincidenConLaBase(string esquema, string tabla)
    {
        await using var b = await CrearAsync();
        await b.ModeloIgualALaBaseAsync(esquema, tabla);
        BaseEfimera.SnapshotAlDia(esquema, tabla);
    }

    // ── Apoyo ───────────────────────────────────────────────────────────────────────────────────

    private static async Task<BaseEfimera> CrearAsync()
    {
        var b = await BaseEfimera.CrearAsync(Migracion231, Ct);
        await SembrarAsync(b);
        return b;
    }

    private static Task SembrarAsync(BaseEfimera b) => b.SqlAsync(
        $"INSERT INTO identity.tenants (id) VALUES ('{Tenant}'); INSERT INTO tramites.procedure_instances (id) VALUES ('{Tramite}');");

    private static string Tramo(string codigo, int min, int? max, bool activo = true) =>
        $"""
        INSERT INTO catalogs.soat_displacement_bands (code, name, min_cc, max_cc, is_active)
        VALUES ('{codigo}', '{codigo}', {min}, {max?.ToString() ?? "NULL"}, {activo})
        """;

    private static string Prima(BaseEfimera b, long monto) =>
        $"""
        INSERT INTO admin.soat_renewal_tariffs (tariff_year, vehicle_tariff_class_id, soat_displacement_band_id, amount_cop)
        SELECT {BaseEfimera.Anio}, '{b.Clase}', id, {monto} FROM catalogs.soat_displacement_bands WHERE code = 'A'
        """;

    private static string Servicio(BaseEfimera b, long monto) =>
        $"""
        INSERT INTO admin.company_flit_service_tariffs (tenant_id, tariff_year, procedure_type_id, amount_cop)
        VALUES ('{Tenant}', {BaseEfimera.Anio}, '{b.Tipo}', {monto})
        """;

    private static string Cotizacion(Guid? id = null, short anio = BaseEfimera.Anio, bool vigente = true) =>
        $"""
        INSERT INTO {Quotes} (id, tenant_id, procedure_instance_id, tariff_year, quoted_at, total_cop, is_current)
        VALUES ('{id ?? Quote}', '{Tenant}', '{Tramite}', {anio}, now(), 0, {vigente})
        """;

    private static string Linea(string rubro, string monto, string estado = "calculated", string motivo = "NULL") =>
        $"""
        INSERT INTO {Lines} (tenant_id, quote_id, concept, status, amount_cop, label, reason_code, sort_order)
        VALUES ('{Tenant}', '{Quote}', '{rubro}', '{estado}', {monto}, 'Rubro', {motivo}, 1)
        """;

    private static string Comparendo(string monto) =>
        $"INSERT INTO {Fines} (tenant_id, quote_id, amount_cop, source_kind) VALUES ('{Tenant}', '{Quote}', {monto}, 'buyer')";

    private static Task EstadoAsync(BaseEfimera b, string estado) =>
        b.SqlAsync($"UPDATE tramites.procedure_instances SET status = '{estado}' WHERE id = '{Tramite}'");

    /// <summary><c>frozen_at</c> de la vigente como texto, o null si no está congelada.</summary>
    private static async Task<string?> CongeladaAsync(BaseEfimera b)
    {
        var valor = await b.EscalarAsync<string>($"SELECT COALESCE(frozen_at::text, '') FROM {Quotes} WHERE id = '{Quote}'");
        return valor.Length == 0 ? null : valor;
    }

    private static Task<List<string>> TriggersAsync(BaseEfimera b, string tabla) =>
        b.ListaAsync($"SELECT tgname::text FROM pg_trigger WHERE NOT tgisinternal AND tgrelid = '{tabla}'::regclass");
}
