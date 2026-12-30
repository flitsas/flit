using FluentAssertions;
using Npgsql;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15312 — DDL 232 (importes obligatorios, historial inalterable y cotización del mismo trámite) contra
/// PostgreSQL real, en una base efímera por prueba. La auditoría real se comprueba al migrar una base completa.
/// </summary>
public sealed class ConciliacionSchemaTests
{
    private const string Migracion231 = BaseEfimera.Migracion231;
    private const string Migracion232 = BaseEfimera.Migracion232;
    private const long Maximo = 999_999_999_999;
    private const string Quotes = "tramites.procedure_instance_quotes";
    private const string Conciliaciones = "tramites.procedure_instance_quote_reconciliations";
    private const string Valores = "ck_procedure_instance_quote_reconciliations_values";
    private const string Inalterable = "tr_procedure_instance_quote_reconciliations_immutable";
    private const string FkCotizacion = "fk_procedure_instance_quote_reconciliations_quotes";

    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid OtroTenant = Guid.NewGuid();
    private static readonly Guid Tramite = Guid.NewGuid();
    private static readonly Guid OtroTramite = Guid.NewGuid();
    private static readonly Guid Quote = Guid.NewGuid();
    private static readonly Guid OtraQuote = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── NOT NULL y CHECK (§4.3) ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("quoted_organism_amount_cop")]
    [InlineData("difference_cop")]
    [InlineData("reconciled_by")]
    public async Task SinComparacionOSinAutor_NoSeGuarda(string columna)
    {
        await using var b = await CrearAsync();

        var act = () => b.SqlAsync(Conciliacion(
            rubro: columna == "quoted_organism_amount_cop" ? "NULL" : "0",
            diferencia: columna == "difference_cop" ? "NULL" : "1",
            autor: columna == "reconciled_by" ? "NULL" : $"'{Tenant}'"));

        var error = (await act.Should().ThrowAsync<PostgresException>()).Which;
        error.SqlState.Should().Be(PostgresErrorCodes.NotNullViolation);
        error.ColumnName.Should().Be(columna);
    }

    [Fact]
    public async Task Importes_DentroDeLimites_YLaDiferenciaEsFacturaMenosRubro()
    {
        await using var b = await CrearAsync();

        await b.RechazaAsync(Conciliacion("0", "0", "0"), Valores);
        await b.RechazaAsync(Conciliacion($"{Maximo + 1}", "0", $"{Maximo + 1}"), Valores);
        await b.RechazaAsync(Conciliacion("1", $"{Maximo + 1}", $"{-Maximo}"), Valores);
        await b.RechazaAsync(Conciliacion("10", "4", "5"), Valores);
        await b.RechazaAsync(Conciliacion("10", "4", "-6"), Valores);

        await b.SqlAsync(Conciliacion($"{Maximo}", "0", $"{Maximo}", vigente: false));
        await b.SqlAsync(Conciliacion("1", $"{Maximo}", $"{1 - Maximo}", vigente: false));
        await b.SqlAsync(Conciliacion("10", "10", "0"));
    }

    // ── CG-7: historial inalterable ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task CG7_CadaColumnaFueraDeLasCuatroPermitidas_SeRechaza()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Conciliacion());
        var cambios = new Dictionary<string, string>
        {
            ["id"] = "gen_random_uuid()",
            ["tenant_id"] = $"'{OtroTenant}'",
            ["procedure_instance_id"] = $"'{OtroTramite}'",
            ["quote_id"] = $"'{OtraQuote}'",
            ["invoice_amount_cop"] = "invoice_amount_cop + 1",
            ["quoted_organism_amount_cop"] = "quoted_organism_amount_cop + 1",
            ["difference_cop"] = "difference_cop + 1",
            ["note"] = "'x'",
            ["reconciled_at"] = "reconciled_at + interval '1 second'",
            ["reconciled_by"] = "gen_random_uuid()",
            ["created_at"] = "created_at + interval '1 second'",
            ["created_by"] = "gen_random_uuid()",
        };
        string[] permitidas = ["is_current", "updated_at", "updated_by", "row_version"];
        (await b.ListaAsync(
            $"SELECT attname::text FROM pg_attribute WHERE attrelid = '{Conciliaciones}'::regclass AND attnum > 0 AND NOT attisdropped"))
            .Should().BeEquivalentTo(cambios.Keys.Concat(permitidas), "toda columna está clasificada");

        foreach (var (columna, valor) in cambios)
            await b.RechazaAsync($"UPDATE {Conciliaciones} SET {columna} = {valor}", Inalterable);
        await b.RechazaAsync(
            $"UPDATE {Conciliaciones} SET is_current = false, invoice_amount_cop = 2, difference_cop = 2", Inalterable);

        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Conciliaciones} WHERE is_current AND row_version = 0")).Should().Be(1);
    }

    [Fact]
    public async Task CG7_DejarDeSerVigente_SePermite_SubeRowVersion_YEntraLaSiguiente()
    {
        await using var b = await CrearAsync();
        await b.SqlAsync(Conciliacion());
        await b.RechazaAsync(Conciliacion("2", "0", "2"), "uq_procedure_instance_quote_reconciliations_current");

        await b.SqlAsync($"UPDATE {Conciliaciones} SET is_current = false, updated_at = now(), updated_by = '{OtroTenant}'");
        await b.SqlAsync(Conciliacion("2", "0", "2"));

        (await b.EscalarAsync<long>(
            $"SELECT count(*) FROM {Conciliaciones} WHERE NOT is_current AND row_version = 1 AND updated_by = '{OtroTenant}' AND reconciled_by = '{Tenant}'"))
            .Should().Be(1);
        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Conciliaciones}")).Should().Be(2);
    }

    [Fact]
    public async Task CG7_ConviveConLosTriggers_NoBloqueaDelete_YNoDependeDelSearchPath()
    {
        await using var b = await CrearAsync();
        (await b.ListaAsync(
            $"SELECT tgname::text FROM pg_trigger WHERE NOT tgisinternal AND tgenabled = 'O' AND tgrelid = '{Conciliaciones}'::regclass"))
            .Should().BeEquivalentTo(
                Inalterable, "tr_procedure_instance_quote_reconciliations_row_version", "tr_procedure_instance_quote_reconciliations_audit");
        (await b.EscalarAsync<string>(
            "SELECT prosecdef::text || ' ' || array_to_string(proconfig, ';') FROM pg_proc WHERE proname = 'trg_quote_reconciliation_immutable'"))
            .Should().Be("false search_path=pg_catalog, pg_temp");
        (await b.EscalarAsync<long>(
            $"SELECT count(*) FROM pg_policy p JOIN pg_class c ON c.oid = p.polrelid WHERE c.oid = '{Conciliaciones}'::regclass AND c.relrowsecurity AND p.polname = 'tenant_isolation'"))
            .Should().Be(1, "la política no cambia");

        await b.SqlAsync(Conciliacion());
        await b.SqlAsync($"DELETE FROM {Conciliaciones}");
        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Conciliaciones}")).Should().Be(0);
    }

    // ── CG-8: la cotización es del mismo trámite y empresa ──────────────────────────────────────

    [Fact]
    public async Task CG8_CotizacionDeOtroTramiteUOtraEmpresa_SeRechaza()
    {
        await using var b = await CrearAsync();

        await b.RechazaAsync(Conciliacion(quote: OtraQuote), FkCotizacion);
        await b.RechazaAsync(Conciliacion(tenant: OtroTenant), FkCotizacion);
        await b.RechazaAsync(Conciliacion(tramite: OtroTramite), FkCotizacion);
        await b.RechazaAsync(Conciliacion(quote: Guid.NewGuid()), FkCotizacion);
        await b.SqlAsync(Conciliacion());

        (await b.ListaAsync(
            $"SELECT conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE contype = 'f' AND conrelid = '{Conciliaciones}'::regclass AND confrelid = '{Quotes}'::regclass"))
            .Should().Equal(
                $"{FkCotizacion} FOREIGN KEY (quote_id, procedure_instance_id, tenant_id) REFERENCES {Quotes}(id, procedure_instance_id, tenant_id) ON UPDATE RESTRICT ON DELETE RESTRICT");
    }

    [Fact]
    public async Task S1_BorrarElTramite_BorraTodo_YLaCotizacionConciliadaNoSeBorraAMano()
    {
        await using var b = await CrearAsync();
        var vieja = Guid.NewGuid();
        await b.SqlAsync(Cotizacion(vieja, Tenant, Tramite, vigente: false));
        await b.SqlAsync(Conciliacion(quote: vieja, vigente: false));
        await b.SqlAsync(Conciliacion());

        await b.RechazaAsync($"DELETE FROM {Quotes} WHERE id = '{Quote}'", FkCotizacion);
        await b.SqlAsync($"DELETE FROM tramites.procedure_instances WHERE id = '{Tramite}'");

        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Conciliaciones}")).Should().Be(0);
        (await b.EscalarAsync<Guid>($"SELECT id FROM {Quotes}")).Should().Be(OtraQuote, "el otro trámite no se toca");
    }

    // ── Datos previos que no cumplen ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("1", "NULL", "1", true, "23502", "quoted_organism_amount_cop")]
    [InlineData("1", "0", "NULL", true, "23502", "difference_cop")]
    [InlineData("1", "0", "1", false, "23502", "reconciled_by")]
    [InlineData("0", "0", "0", true, "23514", Valores)]
    [InlineData("5", "1", "3", true, "23514", Valores)]
    public async Task ConDatosQueNoCumplen_LaMigracionFallaNombrandoElMotivo_YNoCambiaNada(
        string factura, string rubro, string diferencia, bool conAutor, string sqlState, string culpable)
    {
        await using var b = await CrearAsync(Migracion231);
        await b.SqlAsync(Conciliacion(factura, rubro, diferencia, autor: conAutor ? $"'{Tenant}'" : "NULL"));

        await FallaSinCambiarNadaAsync(b, sqlState, culpable);
    }

    [Fact]
    public async Task ConUnaCotizacionDeOtroTramite_LaMigracionFalla_YNoCambiaNada()
    {
        await using var b = await CrearAsync(Migracion231);
        await b.SqlAsync(Conciliacion(quote: OtraQuote));

        await FallaSinCambiarNadaAsync(b, PostgresErrorCodes.ForeignKeyViolation, FkCotizacion);
    }

    // ── Ciclo de la migración ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AplicarDosVeces_YDownUp_ConDatos_DejanElEsquemaExacto()
    {
        await using var b = await CrearAsync(Migracion231);
        var esquema231 = await b.EsquemaAsync();
        await b.AplicarAsync(Migracion232);
        var esquema232 = await b.EsquemaAsync();
        await b.SqlAsync(Conciliacion());

        await b.AplicarAsync(Migracion232);
        (await b.EsquemaAsync()).Should().Equal(esquema232);

        await b.RevertirAsync(Migracion232);
        (await b.EsquemaAsync()).Should().Equal(esquema231);
        (await b.EscalarAsync<long>($"SELECT count(*) FROM {Conciliaciones}")).Should().Be(1, "el Down no pierde datos");

        await b.AplicarAsync(Migracion232);
        (await b.EsquemaAsync()).Should().Equal(esquema232);
    }

    // ── Apoyo ───────────────────────────────────────────────────────────────────────────────────

    private static async Task<BaseEfimera> CrearAsync(string hasta = Migracion232)
    {
        var b = await BaseEfimera.CrearAsync(hasta, Ct);
        await b.SqlAsync(
            $"""
            INSERT INTO identity.tenants (id) VALUES ('{Tenant}'), ('{OtroTenant}');
            INSERT INTO tramites.procedure_instances (id) VALUES ('{Tramite}'), ('{OtroTramite}');
            """);
        await b.SqlAsync(Cotizacion(Quote, Tenant, Tramite));
        await b.SqlAsync(Cotizacion(OtraQuote, Tenant, OtroTramite));
        return b;
    }

    private static async Task FallaSinCambiarNadaAsync(BaseEfimera b, string sqlState, string culpable)
    {
        var filas = $"SELECT string_agg(to_jsonb(r)::text, '|') FROM {Conciliaciones} r";
        var esquema = await b.EsquemaAsync();
        var datos = await b.EscalarAsync<string>(filas);

        var act = () => b.AplicarAsync(Migracion232);

        var error = (await act.Should().ThrowAsync<PostgresException>()).Which;
        error.SqlState.Should().Be(sqlState);
        error.MessageText.Should().Contain(culpable).And.Contain("procedure_instance_quote_reconciliations");
        (await b.EsquemaAsync()).Should().Equal(esquema);
        (await b.EscalarAsync<string>(filas)).Should().Be(datos);
    }

    private static string Cotizacion(Guid id, Guid tenant, Guid tramite, bool vigente = true) =>
        $"""
        INSERT INTO {Quotes} (id, tenant_id, procedure_instance_id, tariff_year, quoted_at, total_cop, is_current)
        VALUES ('{id}', '{tenant}', '{tramite}', {BaseEfimera.Anio}, now(), 0, {vigente})
        """;

    private static string Conciliacion(
        string factura = "1", string rubro = "0", string diferencia = "1", string? autor = null,
        Guid? quote = null, Guid? tramite = null, Guid? tenant = null, bool vigente = true) =>
        $"""
        INSERT INTO {Conciliaciones}
            (tenant_id, procedure_instance_id, quote_id, invoice_amount_cop, quoted_organism_amount_cop,
             difference_cop, reconciled_by, is_current)
        VALUES ('{tenant ?? Tenant}', '{tramite ?? Tramite}', '{quote ?? Quote}', {factura}, {rubro},
            {diferencia}, {autor ?? $"'{Tenant}'"}, {vigente})
        """;
}
