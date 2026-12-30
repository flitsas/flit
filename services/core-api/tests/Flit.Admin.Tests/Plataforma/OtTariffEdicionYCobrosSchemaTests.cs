using FluentAssertions;
using Npgsql;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15316 — DDL 230 (origen y retiro de filas, avisos del lote y cobros adicionales) contra PostgreSQL real.
/// Cada prueba crea una base efímera con las tablas externas mínimas y el DDL 229, porque aquí se aplica, se
/// repite y se revierte DDL: hacerlo sobre la base compartida bloquearía a las demás clases.
/// </summary>
public sealed class OtTariffEdicionYCobrosSchemaTests
{
    private const string Migracion230 = BaseEfimera.Migracion230;
    private const long Maximo = 999_999_999_999;

    private static readonly string[] Importes =
    [
        "total_cop", "organism_rights_cop", "ministry_rights_cop", "runt_rights_cop", "cupl_cop",
        "license_or_plate_cop", "plate_species_cop", "plate_issue_cop", "provisional_permit_cop",
        "taxi_stickers_cop", "operation_card_cop",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Filas ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Filas_OrigenPorDefectoImport_YSoloLosTresValores()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        var fila = await b.FilaAsync("A1");

        (await b.EscalarAsync<string>($"SELECT origin FROM admin.transit_office_tariff_rows WHERE id = '{fila}'")).Should().Be("import");
        foreach (var origen in new[] { "manual", "import_edited", "import" })
            await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET origin = '{origen}' WHERE id = '{fila}'");
        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET origin = 'otro' WHERE id = '{fila}'",
            "ck_transit_office_tariff_rows_origin");
    }

    [Fact]
    public async Task Filas_UnaFilaVigenteNoPuedeTenerFechaDeRetiro()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        var fila = await b.FilaAsync("A1");

        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET retired_at = now() WHERE id = '{fila}'",
            "ck_transit_office_tariff_rows_retired");
        await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET is_current = false, retired_at = now() WHERE id = '{fila}'");
    }

    [Fact]
    public async Task Filas_ElLoteQueLasRetiraTieneLlaveForanea_YBorrarloDejaNull()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        var lote = await b.LoteAsync();
        var fila = await b.FilaAsync("A1", vigente: false);

        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET retired_by_import_id = '{Guid.NewGuid()}' WHERE id = '{fila}'",
            "fk_transit_office_tariff_rows_retired_by_import");
        await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET retired_by_import_id = '{lote}' WHERE id = '{fila}'");
        await b.SqlAsync($"DELETE FROM admin.transit_office_tariff_imports WHERE id = '{lote}'");
        (await b.EscalarAsync<long>(
            $"SELECT count(*) FROM admin.transit_office_tariff_rows WHERE id = '{fila}' AND retired_by_import_id IS NULL")).Should().Be(1);
    }

    [Fact]
    public async Task Filas_ElControlAdmiteRevisar_YSigueRechazandoOtros()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        var fila = await b.FilaAsync("A1");

        foreach (var control in new[] { "REVISAR", "SIN DESGLOSE", "TOTAL EN CERO", "FALTA TOTAL", "OK" })
            await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET control_status = '{control}' WHERE id = '{fila}'");
        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET control_status = 'DUPLICADO' WHERE id = '{fila}'",
            "ck_transit_office_tariff_rows_control_status");
    }

    [Fact]
    public async Task C5_ImportesDeLaFila_EntreCeroYElMaximo()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        var fila = await b.FilaAsync("A1");

        foreach (var columna in Importes)
        {
            var check = "ck_transit_office_tariff_rows_" + columna[..^"_cop".Length];
            foreach (var valido in new[] { "0", $"{Maximo}", "NULL" })
                await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET {columna} = {valido} WHERE id = '{fila}'");
            foreach (var invalido in new[] { -1, Maximo + 1, long.MaxValue })
            {
                await b.RechazaAsync(
                    $"UPDATE admin.transit_office_tariff_rows SET {columna} = {invalido} WHERE id = '{fila}'", check);
            }
        }
    }

    [Fact]
    public async Task H6_UnSoloPrecioBasePorTipoFlitYClase()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        await b.FilaAsync("A1", tipo: b.Tipo);

        await b.RechazaAsync(b.InsertFila("A2", tipo: b.Tipo), "uq_transit_office_tariff_rows_type_class_current");
        await b.FilaAsync("A2", tipo: b.Tipo, variante: "Electrico");
        await b.FilaAsync("A2", tipo: b.Tipo, vigente: false);
        await b.FilaAsync("A2", tipo: b.Tipo, clase: b.OtraClase);
        await b.FilaAsync("A2");
        await b.FilaAsync("A3");
    }

    // ── Lotes ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Lotes_ValoresPorDefecto_YRestricciones()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        var lote = await b.LoteAsync();
        string Set(string cambio) => $"UPDATE admin.transit_office_tariff_imports SET {cambio} WHERE id = '{lote}'";

        (await b.EscalarAsync<string>(
            $"""
            SELECT concat_ws('|', source_format, sin_tipo_activo_count, variante_count, control_no_ok_count,
                tipo_no_reconocido_count, manual_updated_count, manual_retired_count,
                additional_charge_count IS NULL, file_tax_flag IS NULL, base_fingerprint IS NULL, preview_notices::text)
            FROM admin.transit_office_tariff_imports WHERE id = '{lote}'
            """)).Should().Be("single_sheet|0|0|0|0|0|0|t|t|t|{}");

        await b.SqlAsync(Set("source_format = 'workbook'"));
        await b.RechazaAsync(Set("source_format = 'csv'"), "ck_transit_office_tariff_imports_source_format");
        foreach (var marca in new[] { "SI", "NO", "POR_CONFIRMAR" })
            await b.SqlAsync(Set($"file_tax_flag = '{marca}'"));
        await b.RechazaAsync(Set("file_tax_flag = 'QUIZA'"), "ck_transit_office_tariff_imports_file_tax_flag");
        foreach (var conteo in new[]
                 {
                     "row_count", "inserted_count", "updated_count", "retired_count", "sin_tipo_activo_count",
                     "variante_count", "control_no_ok_count", "tipo_no_reconocido_count", "manual_updated_count",
                     "manual_retired_count", "additional_charge_count",
                 })
        {
            await b.RechazaAsync(Set($"{conteo} = -1"), "ck_transit_office_tariff_imports_counts");
        }
    }

    [Fact]
    public async Task H8_RellenaLosConteosDeLosLotesExistentes_YRepetirElScriptNoLosRecalcula()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion229, Ct);
        var lote = await b.LoteAsync();
        var vacio = await b.LoteAsync();
        await b.FilaAsync("A1", tipoTexto: "SIN TIPO ACTIVO", lote: lote);
        await b.FilaAsync("A2", tipoTexto: "SIN TIPO ACTIVO", lote: lote, vigente: false, control: "SIN DESGLOSE");
        await b.FilaAsync("A1", tipoTexto: "VARIANTE", lote: lote, variante: "Electrico");
        await b.FilaAsync("A3", tipoTexto: "MATRICULA_NUEVA", lote: lote);
        const string conteos =
            "SELECT concat_ws('|', sin_tipo_activo_count, variante_count, control_no_ok_count) FROM admin.transit_office_tariff_imports WHERE id = ";

        await b.AplicarAsync(Migracion230);
        (await b.EscalarAsync<string>($"{conteos}'{lote}'")).Should().Be("2|1|1");
        (await b.EscalarAsync<string>($"{conteos}'{vacio}'")).Should().Be("0|0|0");

        await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET flit_type_raw = 'MATRICULA_NUEVA', control_status = 'OK' WHERE import_id = '{lote}'");
        await b.AplicarAsync(Migracion230);
        (await b.EscalarAsync<string>($"{conteos}'{lote}'")).Should().Be("2|1|1", "el historial del lote no cambia al editar sus filas");
    }

    // ── Cobros adicionales ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cobros_ValoresYCombinacionesPermitidas()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);

        await b.SqlAsync(b.InsertCobro("FIJO CERO", monto: "0"));
        await b.SqlAsync(b.InsertCobro("FIJO MAXIMO", monto: $"{Maximo}"));
        await b.SqlAsync(b.InsertCobro("POR ANIO", tipoValor: "POR_ANIO", monto: "5000"));
        await b.SqlAsync(b.InsertCobro("PORCENTAJE", tipoValor: "PORCENTAJE_AVALUO", tasa: "0.010000"));
        await b.SqlAsync(b.InsertCobro("LIQUIDACION", aplica: "POR_CONFIRMAR", tipoValor: "SEGUN_LIQUIDACION"));
        await b.SqlAsync(b.InsertCobro("SI SIN VALOR"));
        await b.SqlAsync(b.InsertCobro("NO APLICA", aplica: "NO_APLICA"));

        await b.RechazaAsync(b.InsertCobro("X", monto: "-1"), "ck_transit_office_additional_charges_amount");
        await b.RechazaAsync(b.InsertCobro("X", monto: $"{Maximo + 1}"), "ck_transit_office_additional_charges_amount");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "PORCENTAJE_AVALUO", tasa: "1.000001"), "ck_transit_office_additional_charges_rate");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "PORCENTAJE_AVALUO", tasa: "-0.01"), "ck_transit_office_additional_charges_rate");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "SEGUN_LIQUIDACION", monto: "1"), "ck_transit_office_additional_charges_value");
        await b.RechazaAsync(b.InsertCobro("X", tasa: "0.5"), "ck_transit_office_additional_charges_value");
        await b.RechazaAsync(b.InsertCobro("X", aplica: "NO_APLICA", monto: "0"), "ck_transit_office_additional_charges_value");
        await b.RechazaAsync(b.InsertCobro("X", aplica: "TAL VEZ"), "ck_transit_office_additional_charges_applies");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "OTRO"), "ck_transit_office_additional_charges_value_type");
        await b.RechazaAsync(b.InsertCobro("RETENCION EN LA FUENTE 1%"), "ck_transit_office_additional_charges_no_retention");
        await b.RechazaAsync("UPDATE admin.transit_office_additional_charges SET origin = 'otro'", "ck_transit_office_additional_charges_origin");
        await b.RechazaAsync("UPDATE admin.transit_office_additional_charges SET retired_at = now()", "ck_transit_office_additional_charges_retired");
    }

    [Fact]
    public async Task Cobros_UnicosMientrasEstanVigentes_YTodasLasClasesCuentaComoUnaClase()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        const string unico = "uq_transit_office_additional_charges_current";

        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Todos"));
        await b.RechazaAsync(b.InsertCobro("GRUA", tramites: "TODOS"), unico);
        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Traspaso"));
        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Todos", clase: b.Clase));
        await b.RechazaAsync(b.InsertCobro("GRUA", tramites: "Todos", clase: b.Clase), unico);

        await b.SqlAsync("UPDATE admin.transit_office_additional_charges SET is_current = false, retired_at = now()");
        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Todos"));
    }

    [Fact]
    public async Task Cobros_LlavesForaneasConIndice_Disparadores_YSinTenant()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);

        (await b.ListaAsync(
            """
            SELECT c.conname || ':' || c.confdeltype::text || c.confupdtype::text FROM pg_constraint c
            WHERE c.contype = 'f' AND c.conrelid = 'admin.transit_office_additional_charges'::regclass
            """)).Should().BeEquivalentTo(
            "fk_transit_office_additional_charges_years:rr",
            "fk_transit_office_additional_charges_transit_offices:rr",
            "fk_transit_office_additional_charges_imports:nr",
            "fk_transit_office_additional_charges_classes:rr",
            "fk_transit_office_additional_charges_retired_by_import:nr");
        (await b.ListaAsync(
            """
            SELECT c.conname::text FROM pg_constraint c
            WHERE c.contype = 'f'
              AND c.conrelid IN ('admin.transit_office_additional_charges'::regclass, 'admin.transit_office_tariff_rows'::regclass)
              AND NOT EXISTS (SELECT 1 FROM pg_index i WHERE i.indrelid = c.conrelid AND i.indpred IS NULL AND i.indkey[0] = c.conkey[1])
            """)).Should().BeEmpty("cada llave foránea lleva índice (A9)");
        (await b.ListaAsync(
            "SELECT tgname::text FROM pg_trigger WHERE NOT tgisinternal AND tgrelid = 'admin.transit_office_additional_charges'::regclass"))
            .Should().BeEquivalentTo(
                "tr_transit_office_additional_charges_row_version", "tr_transit_office_additional_charges_audit");
        (await b.ListaAsync(
            "SELECT attname::text FROM pg_attribute WHERE attrelid = 'admin.transit_office_additional_charges'::regclass AND attname = 'tenant_id'"))
            .Should().BeEmpty("tabla global de plataforma (ADR-0107)");

        await b.SqlAsync(b.InsertCobro("GRUA"));
        await b.SqlAsync("UPDATE admin.transit_office_additional_charges SET observation = 'x'");
        (await b.EscalarAsync<long>("SELECT row_version FROM admin.transit_office_additional_charges")).Should().Be(1);
    }

    // ── Ciclo de la migración ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AplicarDosVeces_NoFalla_NiCambiaElEsquemaNiLosDatos()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        await b.FilaAsync("A1", tipo: b.Tipo, control: "REVISAR");
        await b.SqlAsync(b.InsertCobro("GRUA"));
        var antes = await b.EsquemaAsync();

        await b.AplicarAsync(Migracion230);

        (await b.EsquemaAsync()).Should().Equal(antes);
        (await b.EscalarAsync<long>("SELECT count(*) FROM admin.transit_office_tariff_rows WHERE control_status = 'REVISAR'")).Should().Be(1);
        (await b.EscalarAsync<long>("SELECT count(*) FROM admin.transit_office_additional_charges")).Should().Be(1);
    }

    [Fact]
    public async Task Down_DejaElEsquemaDel229_ConvierteRevisarEnOk_YPermiteVolverASubir()
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion229, Ct);
        var esquema229 = await b.EsquemaAsync();
        await b.AplicarAsync(Migracion230);
        var esquema230 = await b.EsquemaAsync();
        var fila = await b.FilaAsync("A1", control: "REVISAR");
        await b.SqlAsync(b.InsertCobro("GRUA"));

        await b.RevertirAsync(Migracion230);

        (await b.EsquemaAsync()).Should().Equal(esquema229);
        (await b.EscalarAsync<string>($"SELECT control_status FROM admin.transit_office_tariff_rows WHERE id = '{fila}'")).Should().Be("OK");

        await b.AplicarAsync(Migracion230);
        (await b.EsquemaAsync()).Should().BeEquivalentTo(esquema230);
    }

    [Theory]
    [InlineData("importe", "fuera del rango")]
    [InlineData("duplicado", "mismo tipo FLIT y clase")]
    public async Task DatosPreviosQueNoCumplen_DetienenLaMigracionConMensajeClaro(string caso, string mensaje)
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion229, Ct);
        var fila = await b.FilaAsync("A1", tipo: b.Tipo);
        if (caso == "importe")
            await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET cupl_cop = {Maximo + 1} WHERE id = '{fila}'");
        else
            await b.FilaAsync("A2", tipo: b.Tipo);
        var antes = await b.EsquemaAsync();

        var act = () => b.AplicarAsync(Migracion230);

        (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain(mensaje);
        (await b.EsquemaAsync()).Should().Equal(antes, "la migración es transaccional: no deja nada a medias");
    }

    // ── Modelo EF ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("transit_office_tariff_rows")]
    [InlineData("transit_office_tariff_imports")]
    [InlineData("transit_office_additional_charges")]
    public async Task ElModeloEf_YElSnapshot_CoincidenConLaBase(string tabla)
    {
        await using var b = await BaseEfimera.CrearAsync(BaseEfimera.Migracion230, Ct);
        await b.ModeloIgualALaBaseAsync("admin", tabla);
        BaseEfimera.SnapshotAlDia("admin", tabla);
    }
}
